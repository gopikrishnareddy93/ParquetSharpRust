using System;
using System.Buffers.Binary;
using Apache.Arrow;
using Apache.Arrow.Types;

namespace ParquetSharpRust.Arrow;

internal static class ArrowArrayExtensions
{
    // The Arrow C Data Interface does not carry physical buffer lengths; check them before pinning.
    internal static void ValidateBuffers(this IArrowArray array)
    {
        ArgumentNullException.ThrowIfNull(array);
        ValidateBuffers(array, 0, array.Length, 0);
    }

    private static void ValidateBuffers(IArrowArray array, int offset, int length, int depth)
    {
        if (depth > 64) throw new ArgumentException("Arrow nesting exceeds 64 levels.");
        if (array == null) throw new ArgumentNullException(nameof(array));
        if (offset < 0 || length < 0 || offset > array.Length - length)
            throw new ArgumentOutOfRangeException(nameof(length));
        if (length == 0) return;
        var start = checked(array.Offset + offset);
        var end = checked(start + length);
        var data = array.Data;
        var buffers = data.Buffers;
        var type = data.DataType;
        if (buffers.Length > 0 && (array.NullCount > 0 || !buffers[0].IsEmpty))
        {
            if (buffers[0].IsEmpty || end > (long)buffers[0].Length * 8)
                throw new ArgumentException("Arrow validity bitmap is smaller than the requested range.");
        }
        if (type.TypeId == ArrowTypeId.Null) return;
        var width = type.TypeId switch
        {
            ArrowTypeId.Int8 or ArrowTypeId.UInt8 => 1,
            ArrowTypeId.Int16 or ArrowTypeId.UInt16 or ArrowTypeId.HalfFloat => 2,
            ArrowTypeId.Int32 or ArrowTypeId.UInt32 or ArrowTypeId.Float or ArrowTypeId.Date32 or ArrowTypeId.Time32 => 4,
            ArrowTypeId.Int64 or ArrowTypeId.UInt64 or ArrowTypeId.Double or ArrowTypeId.Date64 or ArrowTypeId.Time64
                or ArrowTypeId.Timestamp or ArrowTypeId.Duration => 8,
            ArrowTypeId.Decimal32 => 4,
            ArrowTypeId.Decimal64 => 8,
            ArrowTypeId.Decimal128 => 16,
            ArrowTypeId.Decimal256 => 32,
            ArrowTypeId.FixedSizedBinary => ((FixedSizeBinaryType)type).ByteWidth,
            _ => 0
        };
        if (width > 0)
        {
            RequireArrowBufferBytes(buffers, 1, (long)end * width);
            return;
        }
        if (type.TypeId == ArrowTypeId.Boolean)
        {
            RequireArrowBufferBytes(buffers, 1, ((long)end + 7) / 8);
            return;
        }
        if (type.TypeId is ArrowTypeId.String or ArrowTypeId.Binary or ArrowTypeId.LargeString or ArrowTypeId.LargeBinary)
        {
            var large = type.TypeId is ArrowTypeId.LargeString or ArrowTypeId.LargeBinary;
            var offsets = GetArrowOffsets(buffers, 1, start, end, large);
            if (offsets.First < 0 || offsets.Last < offsets.First)
                throw new ArgumentException("Arrow variable-width offsets are invalid.");
            RequireArrowBufferBytes(buffers, 2, offsets.Last);
            return;
        }
        if (type.TypeId is ArrowTypeId.StringView or ArrowTypeId.BinaryView)
        {
            RequireArrowBufferBytes(buffers, 1, (long)end * 16);
            var views = buffers[1].Span;
            for (var i = start; i < end; ++i)
            {
                if (array.IsNull(i - array.Offset)) continue;
                var view = views.Slice(checked(i * 16), 16);
                var size = BinaryPrimitives.ReadInt32LittleEndian(view);
                if (size < 0) throw new ArgumentException("Arrow view length is negative.");
                if (size <= 12) continue;
                var index = BinaryPrimitives.ReadInt32LittleEndian(view.Slice(8, 4));
                var position = BinaryPrimitives.ReadInt32LittleEndian(view.Slice(12, 4));
                if (index < 0 || position < 0 || index >= buffers.Length - 2)
                    throw new ArgumentException("Arrow view references a missing external buffer.");
                RequireArrowBufferBytes(buffers, index + 2, (long)position + size);
            }
            return;
        }
        if (array is ListArray list)
        {
            var range = GetArrowOffsets(buffers, 1, start, end, false);
            ValidateArrowListRange(list.Values, range, depth);
            return;
        }
        if (array is LargeListArray largeList)
        {
            var range = GetArrowOffsets(buffers, 1, start, end, true);
            ValidateArrowListRange(largeList.Values, range, depth);
            return;
        }
        if (array is FixedSizeListArray fixedList)
        {
            var size = ((FixedSizeListType)type).ListSize;
            ValidateBuffers(fixedList.Values, checked(start * size), checked(length * size), depth + 1);
            return;
        }
        if (array is StructArray structure)
        {
            foreach (var child in structure.Fields)
            {
                var childOffset = child.Offset == 0 && array.Offset != 0 && child.Length >= array.Offset + array.Length
                    ? array.Offset + offset
                    : offset;
                ValidateBuffers(child, childOffset, length, depth + 1);
            }
            return;
        }
        if (array is MapArray map)
        {
            var range = GetArrowOffsets(buffers, 1, start, end, false);
            ValidateArrowListRange(map.Keys, range, depth);
            ValidateArrowListRange(map.Values, range, depth);
            return;
        }
        if (array is DictionaryArray dictionary)
        {
            ValidateBuffers(dictionary.Indices, offset, length, depth + 1);
            for (var i = offset; i < offset + length; ++i)
            {
                if (dictionary.IsNull(i)) continue;
                var index = ArrowColumn.GetDictionaryIndex(dictionary.Indices, i);
                if (index < 0 || index >= dictionary.Dictionary.Length)
                    throw new ArgumentException("Arrow dictionary index is outside its dictionary.");
            }
            ValidateBuffers(dictionary.Dictionary, 0, dictionary.Dictionary.Length, depth + 1);
        }
    }

    private static (long First, long Last) GetArrowOffsets(ArrowBuffer[] buffers, int index, int start, int end, bool large)
    {
        RequireArrowBufferBytes(buffers, index, ((long)end + 1) * (large ? 8 : 4));
        var span = buffers[index].Span;
        var first = 0L;
        var previous = 0L;
        for (var i = start; i <= end; ++i)
        {
            var current = large
                ? BinaryPrimitives.ReadInt64LittleEndian(span.Slice(checked(i * 8), 8))
                : BinaryPrimitives.ReadInt32LittleEndian(span.Slice(checked(i * 4), 4));
            if (current < 0 || i > start && current < previous)
                throw new ArgumentException("Arrow offsets are negative or not monotonic.");
            if (i == start) first = current;
            previous = current;
        }
        return (first, previous);
    }

    private static void ValidateArrowListRange(IArrowArray values, (long First, long Last) range, int depth)
    {
        if (range.First > int.MaxValue || range.Last > values.Length || range.Last < range.First)
            throw new ArgumentException("Arrow list offsets exceed the child array.");
        if (range.Last > range.First)
            ValidateBuffers(values, checked((int)range.First), checked((int)(range.Last - range.First)), depth + 1);
    }

    private static void RequireArrowBufferBytes(ArrowBuffer[] buffers, int index, long length)
    {
        if (index >= buffers.Length || length > buffers[index].Length)
            throw new ArgumentException($"Arrow buffer {index} is smaller than the requested range.");
    }
}
