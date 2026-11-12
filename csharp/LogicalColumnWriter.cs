using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace ParquetSharpRust;

public abstract class LogicalColumnWriter : LogicalColumnStream<ColumnWriter>
{
    protected LogicalColumnWriter(ColumnWriter columnWriter, int bufferLength)
        : base(columnWriter, (columnWriter ?? throw new ArgumentNullException(nameof(columnWriter))).ColumnDescriptor, bufferLength)
    {
    }

    internal static LogicalColumnWriter From(ColumnWriter columnWriter, int bufferLength)
    {
        if (columnWriter == null) throw new ArgumentNullException(nameof(columnWriter));
        var elementType = columnWriter.ResolveLogicalElementType();
        return (LogicalColumnWriter)Activator.CreateInstance(
            typeof(LogicalColumnWriter<>).MakeGenericType(elementType),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null,
            new object[] { columnWriter, bufferLength },
            null)!;
    }

    public abstract TReturn Apply<TReturn>(ILogicalColumnWriterVisitor<TReturn> visitor);
}

public sealed class LogicalColumnWriter<TElement> : LogicalColumnWriter
{
    internal LogicalColumnWriter(ColumnWriter columnWriter, int bufferLength) : base(columnWriter, bufferLength)
    {
        ColumnDescriptor.ValidateTemporalType(typeof(TElement));
        if (ColumnDescriptor.SchemaNode.Parent?.Parent != null)
            _nested = new NestedValue(ColumnDescriptor, typeof(TElement));
        else if (Source.LogicalWriteConverterFactory != LogicalWriteConverterFactory.Default)
            EnsureConverterInitialized(ColumnDescriptor);
    }

    public override TReturn Apply<TReturn>(ILogicalColumnWriterVisitor<TReturn> visitor)
    {
        ThrowIfDisposed();
        if (visitor == null) throw new ArgumentNullException(nameof(visitor));
        return visitor.OnLogicalColumnWriter(this);
    }

    public void WriteBatch(TElement[] values)
    {
        if (values == null) throw new ArgumentNullException(nameof(values));
        WriteBatch(values.AsSpan());
    }

    public void WriteBatch(TElement[] values, int start, int length)
    {
        if (values == null) throw new ArgumentNullException(nameof(values));
        WriteBatch(values.AsSpan(start, length));
    }

    public unsafe void WriteBatch(ReadOnlySpan<TElement> values)
    {
        ThrowIfDisposed();
        Source.BeginWrite();
        try
        {
            var descriptor = ColumnDescriptor;
            if (_nested != null)
            {
                using var nestedBuffer = new ByteBuffer();
                var nestedLevels = new List<short>();
                var repetitions = new List<short>();
                while (!values.IsEmpty)
                {
                    var count = Math.Min(values.Length, BufferLength);
                    nestedBuffer.Clear();
                    nestedLevels.Clear();
                    repetitions.Clear();
                    for (var index = 0; index < count; ++index)
                        _nested.Write(nestedBuffer, values[index], nestedLevels, repetitions);
                    var defined = 0;
                    foreach (var level in nestedLevels)
                        if (level == descriptor.MaxDefinitionLevel) ++defined;
                    Source.WriteBatch(nestedBuffer.WrittenSpan, defined,
                        descriptor.MaxDefinitionLevel == 0 ? default : CollectionsMarshal.AsSpan(nestedLevels),
                        descriptor.MaxRepetitionLevel == 0 ? default : CollectionsMarshal.AsSpan(repetitions));
                    values = values.Slice(count);
                }
                return;
            }
            if (_converterDelegate != null || Source.LogicalWriteConverterFactory != LogicalWriteConverterFactory.Default)
            {
                EnsureConverterInitialized(descriptor);
                WriteBatchWithCustomConverter(values, descriptor);
                return;
            }
            var width = typeof(TElement) == typeof(int) || typeof(TElement) == typeof(uint) || typeof(TElement) == typeof(float) ? 4
                : typeof(TElement) == typeof(long) || typeof(TElement) == typeof(ulong) || typeof(TElement) == typeof(double) ? 8 : 0;
            if (width != 0 && BitConverter.IsLittleEndian)
            {
                var originalLength = values.Length;
                fixed (byte* pointer = &Unsafe.As<TElement, byte>(
                    ref System.Runtime.InteropServices.MemoryMarshal.GetReference(values)))
                {
                    do
                    {
                        var count = Math.Min(values.Length, BufferLength);
                        Source.WriteBatch(new ReadOnlySpan<byte>(pointer + checked((long)(originalLength - values.Length) * width),
                            checked(count * width)), count, default);
                        values = values.Slice(count);
                    } while (!values.IsEmpty);
                }
                return;
            }
            using var buffer = new ByteBuffer();
            var levels = descriptor.Nullable && values.Length != 0
                ? ArrayPool<short>.Shared.Rent(Math.Min(values.Length, BufferLength)) : Array.Empty<short>();
            try
            {
                do
                {
                    var count = Math.Min(values.Length, BufferLength);
                    buffer.Clear();
                    var physicalCount = 0;
                    if (typeof(TElement) == typeof(DateTime) && descriptor.Logical != 7)
                    {
                        var destination = buffer.Append(checked(count * 8));
                        var ticksPerUnit = descriptor.Unit == TimeUnit.Millis ? TimeSpan.TicksPerMillisecond : 10;
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(index * 8, 8),
                                (Unsafe.As<TElement, DateTime>(ref value).Ticks - DateTime.UnixEpoch.Ticks) / ticksPerUnit);
                        }
                        physicalCount = count;
                    }
                    else if (typeof(TElement) == typeof(decimal))
                    {
                        var widthWithPrefix = descriptor.Physical == 1 ? 4 : descriptor.Physical == 2 ? 8 : descriptor.Length + 4;
                        var destination = buffer.Append(checked(count * widthWithPrefix));
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            var encoded = destination.Slice(index * widthWithPrefix, widthWithPrefix);
                            if (descriptor.Physical == 6)
                            {
                                BinaryPrimitives.WriteInt32LittleEndian(encoded, descriptor.Length);
                                encoded = encoded.Slice(4);
                            }
                            DecimalConverter.Write(encoded, Unsafe.As<TElement, decimal>(ref value), descriptor);
                        }
                        physicalCount = count;
                    }
                    else
                    {
                        for (var index = 0; index < count; ++index)
                        {
                            var present = LogicalWrite<TElement>.Value(buffer, values[index], descriptor);
                            if (!present && !descriptor.Nullable) throw new ArgumentException("Null supplied for a required column.");
                            if (descriptor.Nullable) levels[index] = present ? (short)1 : (short)0;
                            if (present) ++physicalCount;
                        }
                    }
                    Source.WriteBatch(buffer.WrittenSpan, physicalCount,
                        descriptor.Nullable ? levels.AsSpan(0, count) : default);
                    values = values.Slice(count);
                }
                while (!values.IsEmpty);
            }
            finally
            {
                if (levels.Length != 0) ArrayPool<short>.Shared.Return(levels, clearArray: true);
            }
        }
        catch
        {
            Source.Fault();
            throw;
        }
        finally
        {
            Source.EndWrite();
        }
    }

    private void EnsureConverterInitialized(ColumnDescriptor descriptor)
    {
        if (_converterDelegate != null) return;
        _converterByteBuffer ??= new ByteBuffer();
        _converterDelegate = descriptor.PhysicalType switch
        {
            PhysicalType.Boolean => Source.LogicalWriteConverterFactory.GetConverter<TElement, bool>(descriptor, _converterByteBuffer),
            PhysicalType.Int32 => Source.LogicalWriteConverterFactory.GetConverter<TElement, int>(descriptor, _converterByteBuffer),
            PhysicalType.Int64 => Source.LogicalWriteConverterFactory.GetConverter<TElement, long>(descriptor, _converterByteBuffer),
            PhysicalType.Int96 => Source.LogicalWriteConverterFactory.GetConverter<TElement, Int96>(descriptor, _converterByteBuffer),
            PhysicalType.Float => Source.LogicalWriteConverterFactory.GetConverter<TElement, float>(descriptor, _converterByteBuffer),
            PhysicalType.Double => Source.LogicalWriteConverterFactory.GetConverter<TElement, double>(descriptor, _converterByteBuffer),
            PhysicalType.ByteArray => Source.LogicalWriteConverterFactory.GetConverter<TElement, ByteArray>(descriptor, _converterByteBuffer),
            PhysicalType.FixedLenByteArray => Source.LogicalWriteConverterFactory.GetConverter<TElement, FixedLenByteArray>(descriptor, _converterByteBuffer),
            _ => throw new NotSupportedException($"Physical type {descriptor.PhysicalType} is not supported.")
        };
    }

    private void WriteBatchWithCustomConverter(ReadOnlySpan<TElement> values, ColumnDescriptor descriptor)
    {
        switch (descriptor.PhysicalType)
        {
            case PhysicalType.Boolean:
                WriteBatchConverted<bool>(values, descriptor);
                break;
            case PhysicalType.Int32:
                WriteBatchConverted<int>(values, descriptor);
                break;
            case PhysicalType.Int64:
                WriteBatchConverted<long>(values, descriptor);
                break;
            case PhysicalType.Int96:
                WriteBatchConverted<Int96>(values, descriptor);
                break;
            case PhysicalType.Float:
                WriteBatchConverted<float>(values, descriptor);
                break;
            case PhysicalType.Double:
                WriteBatchConverted<double>(values, descriptor);
                break;
            case PhysicalType.ByteArray:
                WriteBatchConverted<ByteArray>(values, descriptor);
                break;
            case PhysicalType.FixedLenByteArray:
                WriteBatchConverted<FixedLenByteArray>(values, descriptor);
                break;
            default:
                throw new NotSupportedException($"Physical type {descriptor.PhysicalType} is not supported.");
        }
    }

    private void WriteBatchConverted<TPhysical>(ReadOnlySpan<TElement> values, ColumnDescriptor descriptor)
        where TPhysical : unmanaged
    {
        var converter = (LogicalWrite<TElement, TPhysical>.Converter)_converterDelegate!;
        var converterBuffer = _converterByteBuffer!;
        using var buffer = new ByteBuffer();
        var batchSize = Math.Max(1, Math.Min(values.Length, BufferLength));
        var physicalValues = ArrayPool<TPhysical>.Shared.Rent(batchSize);
        var levels = descriptor.Nullable && values.Length != 0
            ? ArrayPool<short>.Shared.Rent(batchSize)
            : Array.Empty<short>();
        try
        {
            do
            {
                var count = Math.Min(values.Length, BufferLength);
                converterBuffer.Clear();
                buffer.Clear();
                var defLevels = descriptor.Nullable ? levels.AsSpan(0, count) : Span<short>.Empty;
                var nullLevel = descriptor.Nullable ? (short)(descriptor.MaxDefinitionLevel - 1) : (short)0;
                converter(values.Slice(0, count), defLevels, physicalValues.AsSpan(0, count), nullLevel);
                var physicalCount = 0;
                if (!descriptor.Nullable)
                {
                    physicalCount = count;
                }
                else
                {
                    for (var index = 0; index < count; ++index)
                    {
                        if (defLevels[index] == descriptor.MaxDefinitionLevel)
                            ++physicalCount;
                    }
                }
                for (var index = 0; index < physicalCount; ++index)
                {
                    LogicalWrite<TPhysical>.Value(buffer, physicalValues[index], descriptor);
                }
                Source.WriteBatch(buffer.WrittenSpan, physicalCount, defLevels);
                values = values.Slice(count);
            }
            while (!values.IsEmpty);
        }
        finally
        {
            ArrayPool<TPhysical>.Shared.Return(physicalValues, clearArray: true);
            if (levels.Length != 0) ArrayPool<short>.Shared.Return(levels, clearArray: true);
            converterBuffer.Clear();
        }
    }

    public override void Dispose()
    {
        _converterByteBuffer?.Dispose();
        _converterByteBuffer = null;
        _converterDelegate = null;
        base.Dispose();
    }

    private readonly NestedValue? _nested;
    private ByteBuffer? _converterByteBuffer;
    private Delegate? _converterDelegate;
}
