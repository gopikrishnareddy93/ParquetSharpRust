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

    public abstract TReturn Apply<TReturn>(ILogicalColumnWriterVisitor<TReturn> visitor);
}

public sealed class LogicalColumnWriter<TElement> : LogicalColumnWriter
{
    internal LogicalColumnWriter(ColumnWriter columnWriter, int bufferLength) : base(columnWriter, bufferLength)
    {
        ColumnDescriptor.ValidateTemporalType(typeof(TElement));
        if (ColumnDescriptor.SchemaNode.Parent?.Parent != null)
            _nested = new NestedValue(ColumnDescriptor, typeof(TElement));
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

    public override void Dispose() => base.Dispose();

    private readonly NestedValue? _nested;
}
