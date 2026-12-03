using System;

namespace ParquetSharpRust;

public class LogicalWriteConverterFactory
{
    public LogicalWriteConverterFactory()
    {
    }

    public static readonly LogicalWriteConverterFactory Default = new LogicalWriteConverterFactory();

    public virtual Delegate GetConverter<TLogical, TPhysical>(ColumnDescriptor columnDescriptor, ByteBuffer? byteBuffer) =>
        LogicalWrite<TLogical, TPhysical>.GetConverter(columnDescriptor, byteBuffer!);
}

public static class LogicalWrite<TLogical, TPhysical>
{
    public delegate void Converter(ReadOnlySpan<TLogical> source, Span<short> defLevels, Span<TPhysical> destination, short nullLevel);

    public static Delegate GetConverter(ColumnDescriptor columnDescriptor, ByteBuffer byteBuffer)
    {
        if (columnDescriptor == null) throw new ArgumentNullException(nameof(columnDescriptor));
        if (byteBuffer == null) throw new ArgumentNullException(nameof(byteBuffer));
        columnDescriptor.ValidateTemporalType(typeof(TLogical));
        if (columnDescriptor.Unit == TimeUnit.Nanos && columnDescriptor.Logical is 5 or 6 && typeof(TPhysical) != typeof(long))
            throw new NotSupportedException("Nanosecond temporal values require INT64 physical storage.");
        if (typeof(TLogical) == typeof(decimal) && typeof(TPhysical) == typeof(FixedLenByteArray))
        {
            var targetScale = columnDescriptor.TypeScale;
            var typeLength = columnDescriptor.TypeLength;
            if (typeLength <= 0) throw new ArgumentOutOfRangeException(nameof(columnDescriptor));
            return (Converter)((source, defLevels, destination, nullLevel) =>
            {
                var decSpan = System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(
                    ref System.Runtime.CompilerServices.Unsafe.As<TLogical, decimal>(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(source)),
                    source.Length);
                var dstSpan = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(
                    ref System.Runtime.CompilerServices.Unsafe.As<TPhysical, FixedLenByteArray>(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(destination)),
                    destination.Length);
                if (!defLevels.IsEmpty && defLevels.Length < decSpan.Length)
                    throw new ArgumentException("Definition-level destination is shorter than the source.", nameof(defLevels));
                if (dstSpan.Length < decSpan.Length)
                    throw new ArgumentException("Value destination is shorter than the number of defined values.", nameof(destination));
                if (!defLevels.IsEmpty) defLevels.Slice(0, decSpan.Length).Fill(checked((short)(nullLevel + 1)));
                if (decSpan.IsEmpty) return;
                unsafe
                {
                    var block = byteBuffer.Allocate(checked(decSpan.Length * typeLength));
                    var blockSpan = new Span<byte>((void*)block.Pointer, decSpan.Length * typeLength);
                    for (var index = 0; index < decSpan.Length; ++index)
                    {
                        var offset = index * typeLength;
                        DecimalConverter.WriteBigEndianFast(blockSpan.Slice(offset, typeLength), decSpan[index], targetScale);
                        dstSpan[index] = new FixedLenByteArray(IntPtr.Add(block.Pointer, offset));
                    }
                }
            });
        }
        return (Converter)((source, defLevels, destination, nullLevel) =>
            ConvertBatch(source, defLevels, destination, nullLevel, columnDescriptor, byteBuffer));
    }

    private static void ConvertBatch(ReadOnlySpan<TLogical> source, Span<short> defLevels, Span<TPhysical> destination, short nullLevel,
        ColumnDescriptor descriptor, ByteBuffer buffer)
    {
        if (defLevels.IsEmpty && !descriptor.Nullable)
        {
            if (destination.Length < source.Length)
                throw new ArgumentException("Value destination is shorter than the number of defined values.", nameof(destination));
            for (var index = 0; index < source.Length; ++index)
            {
                var value = source[index];
                if (value is null)
                    throw new ArgumentException("Null supplied for a required column.");
                destination[index] = LogicalWrite.ConvertValue<TLogical, TPhysical>(value, descriptor, buffer);
            }
            return;
        }

        var nullableInput = !typeof(TLogical).IsValueType || Nullable.GetUnderlyingType(typeof(TLogical)) != null;
        if (nullableInput && defLevels.Length < source.Length)
            throw new ArgumentException("Definition-level destination is shorter than the source.", nameof(defLevels));
        if (!nullableInput && !defLevels.IsEmpty && defLevels.Length < source.Length)
            throw new ArgumentException("Definition-level destination is shorter than the source.", nameof(defLevels));

        var valueCount = 0;
        for (var index = 0; index < source.Length; ++index)
            if (source[index] is not null) ++valueCount;
        if (destination.Length < valueCount)
            throw new ArgumentException("Value destination is shorter than the number of defined values.", nameof(destination));

        var destinationIndex = 0;
        for (var index = 0; index < source.Length; ++index)
        {
            var value = source[index];
            if (value is null)
            {
                defLevels[index] = nullLevel;
                continue;
            }
            if (!defLevels.IsEmpty) defLevels[index] = checked((short)(nullLevel + 1));
            destination[destinationIndex++] = LogicalWrite.ConvertValue<TLogical, TPhysical>(value, descriptor, buffer);
        }
    }
}
