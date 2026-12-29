using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Threading;
using System.Runtime.CompilerServices;

namespace ParquetSharpRust;

public abstract class LogicalColumnWriter : LogicalColumnStream<ColumnWriter>
{
    protected LogicalColumnWriter(ColumnWriter columnWriter, int bufferLength)
        : base(columnWriter, (columnWriter ?? throw new ArgumentNullException(nameof(columnWriter))).ColumnDescriptor, bufferLength)
    {
    }

    [UnconditionalSuppressMessage("AOT", "IL3050:Calling members annotated with 'RequiresDynamicCodeAttribute' may break functionality when AOT compiling.",
        Justification = "All standard scalar and nullable Parquet types are instantiated directly via static branches; MakeGenericType is only a fallback for nested or custom element types.")]
    internal static LogicalColumnWriter From(ColumnWriter columnWriter, int bufferLength)
    {
        if (columnWriter == null) throw new ArgumentNullException(nameof(columnWriter));
        var elementType = columnWriter.ResolveLogicalElementType();
        if (elementType == typeof(bool)) return new LogicalColumnWriter<bool>(columnWriter, bufferLength);
        if (elementType == typeof(bool?)) return new LogicalColumnWriter<bool?>(columnWriter, bufferLength);
        if (elementType == typeof(sbyte)) return new LogicalColumnWriter<sbyte>(columnWriter, bufferLength);
        if (elementType == typeof(sbyte?)) return new LogicalColumnWriter<sbyte?>(columnWriter, bufferLength);
        if (elementType == typeof(byte)) return new LogicalColumnWriter<byte>(columnWriter, bufferLength);
        if (elementType == typeof(byte?)) return new LogicalColumnWriter<byte?>(columnWriter, bufferLength);
        if (elementType == typeof(short)) return new LogicalColumnWriter<short>(columnWriter, bufferLength);
        if (elementType == typeof(short?)) return new LogicalColumnWriter<short?>(columnWriter, bufferLength);
        if (elementType == typeof(ushort)) return new LogicalColumnWriter<ushort>(columnWriter, bufferLength);
        if (elementType == typeof(ushort?)) return new LogicalColumnWriter<ushort?>(columnWriter, bufferLength);
        if (elementType == typeof(int)) return new LogicalColumnWriter<int>(columnWriter, bufferLength);
        if (elementType == typeof(int?)) return new LogicalColumnWriter<int?>(columnWriter, bufferLength);
        if (elementType == typeof(uint)) return new LogicalColumnWriter<uint>(columnWriter, bufferLength);
        if (elementType == typeof(uint?)) return new LogicalColumnWriter<uint?>(columnWriter, bufferLength);
        if (elementType == typeof(long)) return new LogicalColumnWriter<long>(columnWriter, bufferLength);
        if (elementType == typeof(long?)) return new LogicalColumnWriter<long?>(columnWriter, bufferLength);
        if (elementType == typeof(ulong)) return new LogicalColumnWriter<ulong>(columnWriter, bufferLength);
        if (elementType == typeof(ulong?)) return new LogicalColumnWriter<ulong?>(columnWriter, bufferLength);
        if (elementType == typeof(Int96)) return new LogicalColumnWriter<Int96>(columnWriter, bufferLength);
        if (elementType == typeof(Int96?)) return new LogicalColumnWriter<Int96?>(columnWriter, bufferLength);
        if (elementType == typeof(float)) return new LogicalColumnWriter<float>(columnWriter, bufferLength);
        if (elementType == typeof(float?)) return new LogicalColumnWriter<float?>(columnWriter, bufferLength);
        if (elementType == typeof(double)) return new LogicalColumnWriter<double>(columnWriter, bufferLength);
        if (elementType == typeof(double?)) return new LogicalColumnWriter<double?>(columnWriter, bufferLength);
        if (elementType == typeof(Half)) return new LogicalColumnWriter<Half>(columnWriter, bufferLength);
        if (elementType == typeof(Half?)) return new LogicalColumnWriter<Half?>(columnWriter, bufferLength);
        if (elementType == typeof(string)) return new LogicalColumnWriter<string>(columnWriter, bufferLength);
        if (elementType == typeof(byte[])) return new LogicalColumnWriter<byte[]>(columnWriter, bufferLength);
        if (elementType == typeof(ByteArray)) return new LogicalColumnWriter<ByteArray>(columnWriter, bufferLength);
        if (elementType == typeof(ByteArray?)) return new LogicalColumnWriter<ByteArray?>(columnWriter, bufferLength);
        if (elementType == typeof(FixedLenByteArray)) return new LogicalColumnWriter<FixedLenByteArray>(columnWriter, bufferLength);
        if (elementType == typeof(FixedLenByteArray?)) return new LogicalColumnWriter<FixedLenByteArray?>(columnWriter, bufferLength);
        if (elementType == typeof(Guid)) return new LogicalColumnWriter<Guid>(columnWriter, bufferLength);
        if (elementType == typeof(Guid?)) return new LogicalColumnWriter<Guid?>(columnWriter, bufferLength);
        if (elementType == typeof(decimal)) return new LogicalColumnWriter<decimal>(columnWriter, bufferLength);
        if (elementType == typeof(decimal?)) return new LogicalColumnWriter<decimal?>(columnWriter, bufferLength);
        if (elementType == typeof(Date)) return new LogicalColumnWriter<Date>(columnWriter, bufferLength);
        if (elementType == typeof(Date?)) return new LogicalColumnWriter<Date?>(columnWriter, bufferLength);
        if (elementType == typeof(DateTime)) return new LogicalColumnWriter<DateTime>(columnWriter, bufferLength);
        if (elementType == typeof(DateTime?)) return new LogicalColumnWriter<DateTime?>(columnWriter, bufferLength);
        if (elementType == typeof(DateTimeNanos)) return new LogicalColumnWriter<DateTimeNanos>(columnWriter, bufferLength);
        if (elementType == typeof(DateTimeNanos?)) return new LogicalColumnWriter<DateTimeNanos?>(columnWriter, bufferLength);
        if (elementType == typeof(TimeSpan)) return new LogicalColumnWriter<TimeSpan>(columnWriter, bufferLength);
        if (elementType == typeof(TimeSpan?)) return new LogicalColumnWriter<TimeSpan?>(columnWriter, bufferLength);
        if (elementType == typeof(TimeSpanNanos)) return new LogicalColumnWriter<TimeSpanNanos>(columnWriter, bufferLength);
        if (elementType == typeof(TimeSpanNanos?)) return new LogicalColumnWriter<TimeSpanNanos?>(columnWriter, bufferLength);
        if (elementType == typeof(DateOnly)) return new LogicalColumnWriter<DateOnly>(columnWriter, bufferLength);
        if (elementType == typeof(DateOnly?)) return new LogicalColumnWriter<DateOnly?>(columnWriter, bufferLength);
        if (elementType == typeof(TimeOnly)) return new LogicalColumnWriter<TimeOnly>(columnWriter, bufferLength);
        if (elementType == typeof(TimeOnly?)) return new LogicalColumnWriter<TimeOnly?>(columnWriter, bufferLength);

        return (LogicalColumnWriter)Activator.CreateInstance(
            typeof(LogicalColumnWriter<>).MakeGenericType(elementType),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null,
            new object[] { columnWriter, bufferLength },
            null)!;
    }

    public abstract TReturn Apply<TReturn>(ILogicalColumnWriterVisitor<TReturn> visitor);
    internal abstract void WriteBatchFromArray(Array values);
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

    internal override void WriteBatchFromArray(Array values) =>
        WriteBatch((TElement[])values);

    public void WriteBatch(TElement[] values) => WriteBatch(values, CancellationToken.None);

    public void WriteBatch(TElement[] values, CancellationToken cancellationToken)
    {
        if (values == null) throw new ArgumentNullException(nameof(values));
        WriteBatch(values.AsSpan(), cancellationToken);
    }

    public void WriteBatch(TElement[] values, int start, int length) =>
        WriteBatch(values, start, length, CancellationToken.None);

    public void WriteBatch(TElement[] values, int start, int length, CancellationToken cancellationToken)
    {
        if (values == null) throw new ArgumentNullException(nameof(values));
        WriteBatch(values.AsSpan(start, length), cancellationToken);
    }

    public void WriteBatch(ReadOnlySpan<TElement> values) => WriteBatch(values, CancellationToken.None);

    public unsafe void WriteBatch(ReadOnlySpan<TElement> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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
                        descriptor.MaxRepetitionLevel == 0 ? default : CollectionsMarshal.AsSpan(repetitions),
                        cancellationToken);
                    values = values.Slice(count);
                }
                return;
            }
            if (_converterDelegate != null || Source.LogicalWriteConverterFactory != LogicalWriteConverterFactory.Default)
            {
                EnsureConverterInitialized(descriptor);
                WriteBatchWithCustomConverter(values, descriptor, cancellationToken);
                return;
            }
            var width = typeof(TElement) == typeof(int) || typeof(TElement) == typeof(uint) || typeof(TElement) == typeof(float) ? 4
                : typeof(TElement) == typeof(long) || typeof(TElement) == typeof(ulong) || typeof(TElement) == typeof(double) ? 8 : 0;
            if (width != 0 && BitConverter.IsLittleEndian)
            {
                if (values.IsEmpty)
                {
                    Source.WriteBatch(default, 0, default, cancellationToken: cancellationToken);
                    return;
                }
                var maxBatch = int.MaxValue / width;
                var offset = 0;
                fixed (byte* pointer = &Unsafe.As<TElement, byte>(
                    ref MemoryMarshal.GetReference(values)))
                {
                    while (offset < values.Length)
                    {
                        var count = Math.Min(values.Length - offset, maxBatch);
                        Source.WriteBatch(new ReadOnlySpan<byte>(pointer + (long)offset * width, count * width), count, default,
                            cancellationToken: cancellationToken);
                        offset += count;
                    }
                }
                return;
            }
            var chunkLimit = typeof(TElement) == typeof(decimal) || typeof(TElement) == typeof(decimal?)
                ? Math.Max(BufferLength, 65536)
                : BufferLength;
            var batchCapacity = Math.Min(values.Length, chunkLimit);
            var buffer = _stagingBuffer ??= new ByteBuffer(Math.Max(4096, batchCapacity * 16));
            var levels = descriptor.Nullable && batchCapacity != 0
                ? ArrayPool<short>.Shared.Rent(batchCapacity) : Array.Empty<short>();
            try
            {
                do
                {
                    var count = Math.Min(values.Length, chunkLimit);
                    buffer.Clear();
                    var physicalCount = 0;
                    if (typeof(TElement) == typeof(DateTime) && descriptor.Logical != 7)
                    {
                        var destination = buffer.Append(checked(count * 8));
                        if (descriptor.Unit == TimeUnit.Millis)
                        {
                            for (var index = 0; index < count; ++index)
                            {
                                var value = values[index];
                                BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(index * 8, 8),
                                    (Unsafe.As<TElement, DateTime>(ref value).Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond);
                            }
                        }
                        else
                        {
                            for (var index = 0; index < count; ++index)
                            {
                                var value = values[index];
                                BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(index * 8, 8),
                                    (Unsafe.As<TElement, DateTime>(ref value).Ticks - DateTime.UnixEpoch.Ticks) / 10L);
                            }
                        }
                        if (descriptor.Nullable) levels.AsSpan(0, count).Fill(1);
                        physicalCount = count;
                    }
                    else if (typeof(TElement) == typeof(DateOnly))
                    {
                        var destination = buffer.Append(checked(count * 4));
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(index * 4, 4),
                                Unsafe.As<TElement, DateOnly>(ref value).DayNumber - LogicalWrite<TElement>.EpochDayNumber);
                        }
                        if (descriptor.Nullable) levels.AsSpan(0, count).Fill(1);
                        physicalCount = count;
                    }
                    else if (typeof(TElement) == typeof(TimeOnly) || typeof(TElement) == typeof(TimeSpan))
                    {
                        if (descriptor.Unit == TimeUnit.Millis)
                        {
                            var destination = buffer.Append(checked(count * 4));
                            for (var index = 0; index < count; ++index)
                            {
                                var value = values[index];
                                var ticks = typeof(TElement) == typeof(TimeOnly)
                                    ? Unsafe.As<TElement, TimeOnly>(ref value).Ticks
                                    : Unsafe.As<TElement, TimeSpan>(ref value).Ticks;
                                BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(index * 4, 4),
                                    unchecked((int)(ticks / TimeSpan.TicksPerMillisecond)));
                            }
                        }
                        else
                        {
                            var destination = buffer.Append(checked(count * 8));
                            for (var index = 0; index < count; ++index)
                            {
                                var value = values[index];
                                var ticks = typeof(TElement) == typeof(TimeOnly)
                                    ? Unsafe.As<TElement, TimeOnly>(ref value).Ticks
                                    : Unsafe.As<TElement, TimeSpan>(ref value).Ticks;
                                BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(index * 8, 8),
                                    ticks / 10L);
                            }
                        }
                        if (descriptor.Nullable) levels.AsSpan(0, count).Fill(1);
                        physicalCount = count;
                    }
                    else if (typeof(TElement) == typeof(Guid))
                    {
                        var destination = buffer.Append(checked(count * 16));
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            Unsafe.As<TElement, Guid>(ref value).TryWriteBytes(destination.Slice(index * 16, 16), bigEndian: true, out _);
                        }
                        if (descriptor.Nullable) levels.AsSpan(0, count).Fill(1);
                        physicalCount = count;
                    }
                    else if (typeof(TElement) == typeof(Half))
                    {
                        var destination = buffer.Append(checked(count * 2));
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            BinaryPrimitives.WriteHalfLittleEndian(destination.Slice(index * 2, 2), Unsafe.As<TElement, Half>(ref value));
                        }
                        if (descriptor.Nullable) levels.AsSpan(0, count).Fill(1);
                        physicalCount = count;
                    }
                    else if (typeof(TElement) == typeof(bool))
                    {
                        var destination = buffer.Append(count);
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            destination[index] = Unsafe.As<TElement, bool>(ref value) ? (byte)1 : (byte)0;
                        }
                        if (descriptor.Nullable) levels.AsSpan(0, count).Fill(1);
                        physicalCount = count;
                    }
                    else if (typeof(TElement) == typeof(decimal))
                    {
                        var physical = descriptor.Physical;
                        var precision = descriptor.Precision;
                        var targetScale = descriptor.Scale;
                        var elemWidth = physical == 1 ? 4 : physical == 2 ? 8 : descriptor.Length;
                        var destination = buffer.Append(checked(count * elemWidth));
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            DecimalConverter.Write(destination.Slice(index * elemWidth, elemWidth),
                                Unsafe.As<TElement, decimal>(ref value), physical, precision, targetScale);
                        }
                        if (descriptor.Nullable) levels.AsSpan(0, count).Fill(1);
                        physicalCount = count;
                    }
                    else if (typeof(TElement) == typeof(string))
                    {
                        if (descriptor.Nullable)
                        {
                            for (var index = 0; index < count; ++index)
                            {
                                var value = values[index];
                                var text = Unsafe.As<TElement, string?>(ref value);
                                if (text is null)
                                {
                                    levels[index] = 0;
                                }
                                else
                                {
                                    levels[index] = 1;
                                    ++physicalCount;
                                    buffer.AppendUtf8(text);
                                }
                            }
                        }
                        else
                        {
                            for (var index = 0; index < count; ++index)
                            {
                                var value = values[index];
                                var text = Unsafe.As<TElement, string?>(ref value);
                                if (text is null) throw new ArgumentException("Null supplied for a required column.");
                                buffer.AppendUtf8(text);
                            }
                            physicalCount = count;
                        }
                    }
                    else if (typeof(TElement) == typeof(byte[]))
                    {
                        var isFixed = descriptor.Physical == 6;
                        var fixedLen = descriptor.Length;
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            var bytes = Unsafe.As<TElement, byte[]?>(ref value);
                            if (bytes is null)
                            {
                                if (!descriptor.Nullable) throw new ArgumentException("Null supplied for a required column.");
                                levels[index] = 0;
                            }
                            else
                            {
                                if (descriptor.Nullable) levels[index] = 1;
                                ++physicalCount;
                                if (isFixed)
                                {
                                    if (bytes.Length != fixedLen)
                                        throw new ArgumentException($"Fixed-length byte array column '{descriptor.Name}' requires {fixedLen} bytes, got {bytes.Length}.");
                                    if (fixedLen > 0)
                                    {
                                        bytes.AsSpan().CopyTo(buffer.Append(fixedLen));
                                    }
                                    else
                                    {
                                        var destination = buffer.Append(4);
                                        BinaryPrimitives.WriteInt32LittleEndian(destination, 0);
                                    }
                                }
                                else
                                {
                                    var destination = buffer.Append(checked(4 + bytes.Length));
                                    BinaryPrimitives.WriteInt32LittleEndian(destination, bytes.Length);
                                    bytes.AsSpan().CopyTo(destination.Slice(4));
                                }
                            }
                        }
                    }
                    else if (typeof(TElement) == typeof(int?))
                    {
                        var destination = buffer.ReserveSpan(checked(count * 4));
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            var item = Unsafe.As<TElement, int?>(ref value);
                            if (item.HasValue)
                            {
                                if (descriptor.Nullable) levels[index] = 1;
                                BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(physicalCount * 4, 4), item.GetValueOrDefault());
                                ++physicalCount;
                            }
                            else
                            {
                                if (!descriptor.Nullable) throw new ArgumentException("Null supplied for a required column.");
                                levels[index] = 0;
                            }
                        }
                        buffer.Advance(physicalCount * 4);
                    }
                    else if (typeof(TElement) == typeof(long?))
                    {
                        var destination = buffer.ReserveSpan(checked(count * 8));
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            var item = Unsafe.As<TElement, long?>(ref value);
                            if (item.HasValue)
                            {
                                if (descriptor.Nullable) levels[index] = 1;
                                BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(physicalCount * 8, 8), item.GetValueOrDefault());
                                ++physicalCount;
                            }
                            else
                            {
                                if (!descriptor.Nullable) throw new ArgumentException("Null supplied for a required column.");
                                levels[index] = 0;
                            }
                        }
                        buffer.Advance(physicalCount * 8);
                    }
                    else if (typeof(TElement) == typeof(double?))
                    {
                        var destination = buffer.ReserveSpan(checked(count * 8));
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            var item = Unsafe.As<TElement, double?>(ref value);
                            if (item.HasValue)
                            {
                                if (descriptor.Nullable) levels[index] = 1;
                                BinaryPrimitives.WriteDoubleLittleEndian(destination.Slice(physicalCount * 8, 8), item.GetValueOrDefault());
                                ++physicalCount;
                            }
                            else
                            {
                                if (!descriptor.Nullable) throw new ArgumentException("Null supplied for a required column.");
                                levels[index] = 0;
                            }
                        }
                        buffer.Advance(physicalCount * 8);
                    }
                    else if (typeof(TElement) == typeof(float?))
                    {
                        var destination = buffer.ReserveSpan(checked(count * 4));
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            var item = Unsafe.As<TElement, float?>(ref value);
                            if (item.HasValue)
                            {
                                if (descriptor.Nullable) levels[index] = 1;
                                BinaryPrimitives.WriteSingleLittleEndian(destination.Slice(physicalCount * 4, 4), item.GetValueOrDefault());
                                ++physicalCount;
                            }
                            else
                            {
                                if (!descriptor.Nullable) throw new ArgumentException("Null supplied for a required column.");
                                levels[index] = 0;
                            }
                        }
                        buffer.Advance(physicalCount * 4);
                    }
                    else if (typeof(TElement) == typeof(bool?))
                    {
                        var destination = buffer.ReserveSpan(count);
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            var item = Unsafe.As<TElement, bool?>(ref value);
                            if (item.HasValue)
                            {
                                if (descriptor.Nullable) levels[index] = 1;
                                destination[physicalCount] = item.GetValueOrDefault() ? (byte)1 : (byte)0;
                                ++physicalCount;
                            }
                            else
                            {
                                if (!descriptor.Nullable) throw new ArgumentException("Null supplied for a required column.");
                                levels[index] = 0;
                            }
                        }
                        buffer.Advance(physicalCount);
                    }
                    else if (typeof(TElement) == typeof(DateTime?) && descriptor.Logical != 7)
                    {
                        var destination = buffer.ReserveSpan(checked(count * 8));
                        if (descriptor.Unit == TimeUnit.Millis)
                        {
                            for (var index = 0; index < count; ++index)
                            {
                                var value = values[index];
                                var item = Unsafe.As<TElement, DateTime?>(ref value);
                                if (item.HasValue)
                                {
                                    if (descriptor.Nullable) levels[index] = 1;
                                    BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(physicalCount * 8, 8),
                                        (item.GetValueOrDefault().Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond);
                                    ++physicalCount;
                                }
                                else
                                {
                                    if (!descriptor.Nullable) throw new ArgumentException("Null supplied for a required column.");
                                    levels[index] = 0;
                                }
                            }
                        }
                        else
                        {
                            for (var index = 0; index < count; ++index)
                            {
                                var value = values[index];
                                var item = Unsafe.As<TElement, DateTime?>(ref value);
                                if (item.HasValue)
                                {
                                    if (descriptor.Nullable) levels[index] = 1;
                                    BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(physicalCount * 8, 8),
                                        (item.GetValueOrDefault().Ticks - DateTime.UnixEpoch.Ticks) / 10L);
                                    ++physicalCount;
                                }
                                else
                                {
                                    if (!descriptor.Nullable) throw new ArgumentException("Null supplied for a required column.");
                                    levels[index] = 0;
                                }
                            }
                        }
                        buffer.Advance(physicalCount * 8);
                    }
                    else if (typeof(TElement) == typeof(decimal?))
                    {
                        var physical = descriptor.Physical;
                        var precision = descriptor.Precision;
                        var targetScale = descriptor.Scale;
                        var elemWidth = physical == 1 ? 4 : physical == 2 ? 8 : descriptor.Length;
                        var destination = buffer.ReserveSpan(checked(count * elemWidth));
                        for (var index = 0; index < count; ++index)
                        {
                            var value = values[index];
                            var item = Unsafe.As<TElement, decimal?>(ref value);
                            if (item.HasValue)
                            {
                                if (descriptor.Nullable) levels[index] = 1;
                                DecimalConverter.Write(destination.Slice(physicalCount * elemWidth, elemWidth),
                                    item.GetValueOrDefault(), physical, precision, targetScale);
                                ++physicalCount;
                            }
                            else
                            {
                                if (!descriptor.Nullable) throw new ArgumentException("Null supplied for a required column.");
                                levels[index] = 0;
                            }
                        }
                        buffer.Advance(physicalCount * elemWidth);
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
                        descriptor.Nullable ? levels.AsSpan(0, count) : default, cancellationToken: cancellationToken);
                    values = values.Slice(count);
                }
                while (!values.IsEmpty);
            }
            finally
            {
                if (levels.Length != 0) ArrayPool<short>.Shared.Return(levels, clearArray: false);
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

    private void WriteBatchWithCustomConverter(ReadOnlySpan<TElement> values, ColumnDescriptor descriptor, CancellationToken cancellationToken)
    {
        switch (descriptor.PhysicalType)
        {
            case PhysicalType.Boolean:
                WriteBatchConverted<bool>(values, descriptor, cancellationToken);
                break;
            case PhysicalType.Int32:
                WriteBatchConverted<int>(values, descriptor, cancellationToken);
                break;
            case PhysicalType.Int64:
                WriteBatchConverted<long>(values, descriptor, cancellationToken);
                break;
            case PhysicalType.Int96:
                WriteBatchConverted<Int96>(values, descriptor, cancellationToken);
                break;
            case PhysicalType.Float:
                WriteBatchConverted<float>(values, descriptor, cancellationToken);
                break;
            case PhysicalType.Double:
                WriteBatchConverted<double>(values, descriptor, cancellationToken);
                break;
            case PhysicalType.ByteArray:
                WriteBatchConverted<ByteArray>(values, descriptor, cancellationToken);
                break;
            case PhysicalType.FixedLenByteArray:
                WriteBatchConverted<FixedLenByteArray>(values, descriptor, cancellationToken);
                break;
            default:
                throw new NotSupportedException($"Physical type {descriptor.PhysicalType} is not supported.");
        }
    }

    private unsafe void WriteBatchConverted<TPhysical>(ReadOnlySpan<TElement> values, ColumnDescriptor descriptor, CancellationToken cancellationToken)
        where TPhysical : unmanaged
    {
        var converter = (LogicalWrite<TElement, TPhysical>.Converter)_converterDelegate!;
        var converterBuffer = _converterByteBuffer!;
        var buffer = _stagingBuffer ??= new ByteBuffer();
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
                if (typeof(TPhysical) == typeof(int) || typeof(TPhysical) == typeof(float)
                    || typeof(TPhysical) == typeof(long) || typeof(TPhysical) == typeof(double)
                    || typeof(TPhysical) == typeof(Int96))
                {
                    var byteSlice = MemoryMarshal.AsBytes(physicalValues.AsSpan(0, physicalCount));
                    Source.WriteBatch(byteSlice, physicalCount, defLevels, cancellationToken: cancellationToken);
                }
                else if (typeof(TPhysical) == typeof(bool))
                {
                    var destination = buffer.Append(physicalCount);
                    for (var index = 0; index < physicalCount; ++index)
                    {
                        var val = physicalValues[index];
                        destination[index] = Unsafe.As<TPhysical, bool>(ref val) ? (byte)1 : (byte)0;
                    }
                    Source.WriteBatch(buffer.WrittenSpan, physicalCount, defLevels, cancellationToken: cancellationToken);
                }
                else if (typeof(TPhysical) == typeof(ByteArray))
                {
                    var isFixed = descriptor.Physical == 6;
                    var fixedLen = descriptor.Length;
                    var totalBytes = 0;
                    for (var index = 0; index < physicalCount; ++index)
                    {
                        var val = physicalValues[index];
                        var ba = Unsafe.As<TPhysical, ByteArray>(ref val);
                        if (isFixed && ba.Length != fixedLen)
                            throw new ArgumentException($"Fixed-length byte array column '{descriptor.Name}' requires {fixedLen} bytes, got {ba.Length}.");
                        totalBytes = checked(totalBytes + 4 + ba.Length);
                    }
                    var destination = buffer.Append(totalBytes);
                    var offset = 0;
                    for (var index = 0; index < physicalCount; ++index)
                    {
                        var val = physicalValues[index];
                        var ba = Unsafe.As<TPhysical, ByteArray>(ref val);
                        BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(offset, 4), ba.Length);
                        offset += 4;
                        if (ba.Length > 0)
                        {
                            new ReadOnlySpan<byte>((void*)ba.Pointer, ba.Length).CopyTo(destination.Slice(offset, ba.Length));
                            offset += ba.Length;
                        }
                    }
                    Source.WriteBatch(buffer.WrittenSpan, physicalCount, defLevels, cancellationToken: cancellationToken);
                }
                else if (typeof(TPhysical) == typeof(FixedLenByteArray))
                {
                    var fixedLen = descriptor.Length;
                    if (fixedLen > 0)
                    {
                        var destination = buffer.Append(checked(physicalCount * fixedLen));
                        for (var index = 0; index < physicalCount; ++index)
                        {
                            var val = physicalValues[index];
                            var fba = Unsafe.As<TPhysical, FixedLenByteArray>(ref val);
                            new ReadOnlySpan<byte>((void*)fba.Pointer, fixedLen).CopyTo(destination.Slice(index * fixedLen, fixedLen));
                        }
                    }
                    else
                    {
                        var destination = buffer.Append(checked(physicalCount * 4));
                        destination.Clear();
                    }
                    Source.WriteBatch(buffer.WrittenSpan, physicalCount, defLevels, cancellationToken: cancellationToken);
                }
                else
                {
                    for (var index = 0; index < physicalCount; ++index)
                    {
                        LogicalWrite<TPhysical>.Value(buffer, physicalValues[index], descriptor);
                    }
                    Source.WriteBatch(buffer.WrittenSpan, physicalCount, defLevels, cancellationToken: cancellationToken);
                }
                values = values.Slice(count);
            }
            while (!values.IsEmpty);
        }
        finally
        {
            ArrayPool<TPhysical>.Shared.Return(physicalValues, clearArray: false);
            if (levels.Length != 0) ArrayPool<short>.Shared.Return(levels, clearArray: false);
            converterBuffer.Clear();
        }
    }

    public override void Dispose()
    {
        _stagingBuffer?.Dispose();
        _stagingBuffer = null;
        _converterByteBuffer?.Dispose();
        _converterByteBuffer = null;
        _converterDelegate = null;
        base.Dispose();
    }

    private readonly NestedValue? _nested;
    private ByteBuffer? _stagingBuffer;
    private ByteBuffer? _converterByteBuffer;
    private Delegate? _converterDelegate;
}
