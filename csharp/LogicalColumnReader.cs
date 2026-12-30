using System;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using TextEncoding = System.Text.Encoding;

namespace ParquetSharpRust;

public class LogicalColumnReader : LogicalColumnStream<ColumnReader>
{
    internal LogicalColumnReader(ColumnReader reader, int bufferLength, bool useNesting = false)
        : base(reader, reader.ColumnDescriptor, bufferLength)
    {
        _useNesting = useNesting;
    }

    [UnconditionalSuppressMessage("AOT", "IL3050:Calling members annotated with 'RequiresDynamicCodeAttribute' may break functionality when AOT compiling.",
        Justification = "All standard scalar and nullable Parquet types are instantiated directly via static branches; MakeGenericType is only a fallback for nested or custom element types.")]
    internal static LogicalColumnReader Create(ColumnReader reader, Type elementType, int bufferLength)
    {
        if (elementType == typeof(bool)) return new LogicalColumnReader<bool>(reader, bufferLength);
        if (elementType == typeof(bool?)) return new LogicalColumnReader<bool?>(reader, bufferLength);
        if (elementType == typeof(sbyte)) return new LogicalColumnReader<sbyte>(reader, bufferLength);
        if (elementType == typeof(sbyte?)) return new LogicalColumnReader<sbyte?>(reader, bufferLength);
        if (elementType == typeof(byte)) return new LogicalColumnReader<byte>(reader, bufferLength);
        if (elementType == typeof(byte?)) return new LogicalColumnReader<byte?>(reader, bufferLength);
        if (elementType == typeof(short)) return new LogicalColumnReader<short>(reader, bufferLength);
        if (elementType == typeof(short?)) return new LogicalColumnReader<short?>(reader, bufferLength);
        if (elementType == typeof(ushort)) return new LogicalColumnReader<ushort>(reader, bufferLength);
        if (elementType == typeof(ushort?)) return new LogicalColumnReader<ushort?>(reader, bufferLength);
        if (elementType == typeof(int)) return new LogicalColumnReader<int>(reader, bufferLength);
        if (elementType == typeof(int?)) return new LogicalColumnReader<int?>(reader, bufferLength);
        if (elementType == typeof(uint)) return new LogicalColumnReader<uint>(reader, bufferLength);
        if (elementType == typeof(uint?)) return new LogicalColumnReader<uint?>(reader, bufferLength);
        if (elementType == typeof(long)) return new LogicalColumnReader<long>(reader, bufferLength);
        if (elementType == typeof(long?)) return new LogicalColumnReader<long?>(reader, bufferLength);
        if (elementType == typeof(ulong)) return new LogicalColumnReader<ulong>(reader, bufferLength);
        if (elementType == typeof(ulong?)) return new LogicalColumnReader<ulong?>(reader, bufferLength);
        if (elementType == typeof(Int96)) return new LogicalColumnReader<Int96>(reader, bufferLength);
        if (elementType == typeof(Int96?)) return new LogicalColumnReader<Int96?>(reader, bufferLength);
        if (elementType == typeof(float)) return new LogicalColumnReader<float>(reader, bufferLength);
        if (elementType == typeof(float?)) return new LogicalColumnReader<float?>(reader, bufferLength);
        if (elementType == typeof(double)) return new LogicalColumnReader<double>(reader, bufferLength);
        if (elementType == typeof(double?)) return new LogicalColumnReader<double?>(reader, bufferLength);
        if (elementType == typeof(Half)) return new LogicalColumnReader<Half>(reader, bufferLength);
        if (elementType == typeof(Half?)) return new LogicalColumnReader<Half?>(reader, bufferLength);
        if (elementType == typeof(string)) return new LogicalColumnReader<string>(reader, bufferLength);
        if (elementType == typeof(byte[])) return new LogicalColumnReader<byte[]>(reader, bufferLength);
        if (elementType == typeof(ByteArray)) return new LogicalColumnReader<ByteArray>(reader, bufferLength);
        if (elementType == typeof(ByteArray?)) return new LogicalColumnReader<ByteArray?>(reader, bufferLength);
        if (elementType == typeof(FixedLenByteArray)) return new LogicalColumnReader<FixedLenByteArray>(reader, bufferLength);
        if (elementType == typeof(FixedLenByteArray?)) return new LogicalColumnReader<FixedLenByteArray?>(reader, bufferLength);
        if (elementType == typeof(Guid)) return new LogicalColumnReader<Guid>(reader, bufferLength);
        if (elementType == typeof(Guid?)) return new LogicalColumnReader<Guid?>(reader, bufferLength);
        if (elementType == typeof(decimal)) return new LogicalColumnReader<decimal>(reader, bufferLength);
        if (elementType == typeof(decimal?)) return new LogicalColumnReader<decimal?>(reader, bufferLength);
        if (elementType == typeof(Date)) return new LogicalColumnReader<Date>(reader, bufferLength);
        if (elementType == typeof(Date?)) return new LogicalColumnReader<Date?>(reader, bufferLength);
        if (elementType == typeof(DateTime)) return new LogicalColumnReader<DateTime>(reader, bufferLength);
        if (elementType == typeof(DateTime?)) return new LogicalColumnReader<DateTime?>(reader, bufferLength);
        if (elementType == typeof(DateTimeNanos)) return new LogicalColumnReader<DateTimeNanos>(reader, bufferLength);
        if (elementType == typeof(DateTimeNanos?)) return new LogicalColumnReader<DateTimeNanos?>(reader, bufferLength);
        if (elementType == typeof(TimeSpan)) return new LogicalColumnReader<TimeSpan>(reader, bufferLength);
        if (elementType == typeof(TimeSpan?)) return new LogicalColumnReader<TimeSpan?>(reader, bufferLength);
        if (elementType == typeof(TimeSpanNanos)) return new LogicalColumnReader<TimeSpanNanos>(reader, bufferLength);
        if (elementType == typeof(TimeSpanNanos?)) return new LogicalColumnReader<TimeSpanNanos?>(reader, bufferLength);
        if (elementType == typeof(DateOnly)) return new LogicalColumnReader<DateOnly>(reader, bufferLength);
        if (elementType == typeof(DateOnly?)) return new LogicalColumnReader<DateOnly?>(reader, bufferLength);
        if (elementType == typeof(TimeOnly)) return new LogicalColumnReader<TimeOnly>(reader, bufferLength);
        if (elementType == typeof(TimeOnly?)) return new LogicalColumnReader<TimeOnly?>(reader, bufferLength);

        return (LogicalColumnReader)Activator.CreateInstance(
            typeof(LogicalColumnReader<>).MakeGenericType(elementType),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: new object[] { reader, bufferLength },
            culture: null)!;
    }

    public virtual TReturn Apply<TReturn>(ILogicalColumnReaderVisitor<TReturn> visitor)
    {
        ThrowIfDisposed();
        if (visitor == null) throw new ArgumentNullException(nameof(visitor));
        var elementType = ColumnDescriptor.GetSystemTypes(
            Source.LogicalTypeFactory ?? LogicalTypeFactory.Default, null, _useNesting).Item3;
        var reader = Create(Source, elementType, BufferLength);
        return reader.Apply(visitor);
    }

    public long Skip(long numRowsToSkip)
    {
        ThrowIfDisposed();
        return Source.Skip(numRowsToSkip);
    }

    public bool HasNext
    {
        get { ThrowIfDisposed(); return Source.HasNext; }
    }

    private readonly bool _useNesting;
}

public sealed class LogicalColumnReader<TElement> : LogicalColumnReader, IEnumerable<TElement>
{
    internal LogicalColumnReader(ColumnReader reader, int bufferLength) : base(reader, bufferLength)
    {
        ColumnDescriptor.ValidateTemporalType(typeof(TElement));
        if (ColumnDescriptor.SchemaNode.Parent?.Parent != null)
            _nested = new NestedValue(ColumnDescriptor, typeof(TElement));
    }

    public new long Skip(long numRowsToSkip) => base.Skip(numRowsToSkip);

    public new bool HasNext => base.HasNext;

    public override TReturn Apply<TReturn>(ILogicalColumnReaderVisitor<TReturn> visitor)
    {
        ThrowIfDisposed();
        if (visitor == null) throw new ArgumentNullException(nameof(visitor));
        return visitor.OnLogicalColumnReader(this);
    }

    public TElement[] ReadAll(int rows)
    {
        if (rows < 0) throw new ArgumentOutOfRangeException(nameof(rows));
        var values = new TElement[rows];
        var count = ReadBatch(values.AsSpan());
        return count == rows ? values : values.AsSpan(0, count).ToArray();
    }

    public int ReadBatch(TElement[] destination, int start, int length)
    {
        if (destination == null) throw new ArgumentNullException(nameof(destination));
        return ReadBatch(destination.AsSpan(start, length));
    }

    public int ReadBatch(Span<TElement> destination)
    {
        ThrowIfDisposed();
        if (destination.IsEmpty || !HasNext) return 0;

        if (_nested == null && Source.ColumnDescriptor.MaxRepetitionLevel == 0)
        {
            if (ReferenceEquals(Source.LogicalReadConverterFactory, LogicalReadConverterFactory.Default))
            {
                if (TryReadFlatBatchFast(destination, out var fastRead))
                    return fastRead;
            }
            else if (TryReadFlatBatchWithCustomFactory(destination, out var customRead))
            {
                return customRead;
            }
        }

        var count = 0;
        while (count < destination.Length && HasNext)
        {
            destination[count++] = ReadValue();
        }
        return count;
    }

    public IEnumerator<TElement> GetEnumerator()
    {
        while (HasNext)
        {
            yield return ReadValue();
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private TElement ReadValue()
    {
        if (_nested != null) return (TElement)_nested.Read(Source)!;
        return LogicalValueConverter.Convert<TElement>(Source.ReadNextValue(out _), ColumnDescriptor);
    }

    private bool TryReadFlatBatchWithCustomFactory(Span<TElement> destination, out int recordsRead)
    {
        switch (Source.Type)
        {
            case PhysicalType.Boolean:
                return InvokeCustomConverter(destination, (ColumnReader<bool>)Source, out recordsRead);
            case PhysicalType.Int32:
                return InvokeCustomConverter(destination, (ColumnReader<int>)Source, out recordsRead);
            case PhysicalType.Int64:
                return InvokeCustomConverter(destination, (ColumnReader<long>)Source, out recordsRead);
            case PhysicalType.Int96:
                return InvokeCustomConverter(destination, (ColumnReader<Int96>)Source, out recordsRead);
            case PhysicalType.Float:
                return InvokeCustomConverter(destination, (ColumnReader<float>)Source, out recordsRead);
            case PhysicalType.Double:
                return InvokeCustomConverter(destination, (ColumnReader<double>)Source, out recordsRead);
            case PhysicalType.ByteArray:
            case PhysicalType.FixedLenByteArray:
                return InvokeCustomConverter(destination, (ColumnReader<byte[]>)Source, out recordsRead);
            default:
                recordsRead = 0;
                return false;
        }
    }

    private bool InvokeCustomConverter<TPhysical>(
        Span<TElement> destination,
        ColumnReader<TPhysical> physicalReader,
        out int recordsRead)
    {
        var factory = Source.LogicalReadConverterFactory;
        using var chunkMeta = Source.GetColumnChunkMetaData() ?? new ColumnChunkMetaData(default);
        Delegate converter;
        try
        {
            converter = factory.GetConverter<TElement, TPhysical>(ColumnDescriptor, chunkMeta);
        }
        catch
        {
            recordsRead = 0;
            return false;
        }

        if (converter is LogicalRead<TElement, TPhysical>.Converter spanConverter)
        {
            recordsRead = physicalReader.AdvanceFlatBatch(
                destination.Length,
                out var defLevels,
                out var valueStart,
                out var valuesRead);
            if (recordsRead == 0) return true;
            var maxDef = ColumnDescriptor.MaxDefinitionLevel;
            if (maxDef > 0 && !IsNullableElementType && valuesRead < recordsRead)
                throw new ParquetException("A null Parquet value cannot be converted to a non-nullable type.");
            ReadOnlySpan<short> effectiveDefLevels = defLevels;
            short[]? synthesizedDefs = null;
            if (effectiveDefLevels.IsEmpty && maxDef == 0)
            {
                synthesizedDefs = new short[recordsRead];
                effectiveDefLevels = synthesizedDefs;
            }
            var valuesSpan = physicalReader.MaterializedValues.AsSpan(valueStart, valuesRead);
            spanConverter(valuesSpan, effectiveDefLevels, destination.Slice(0, recordsRead), maxDef);
            return true;
        }

        if (converter is Func<TPhysical, TElement> funcConverter)
        {
            recordsRead = physicalReader.AdvanceFlatBatch(
                destination.Length,
                out var defLevels,
                out var valueStart,
                out var valuesRead);
            if (recordsRead == 0) return true;
            var valuesSpan = physicalReader.MaterializedValues.AsSpan(valueStart, valuesRead);
            ConvertBatch(valuesSpan, defLevels, destination.Slice(0, recordsRead), ColumnDescriptor.MaxDefinitionLevel, funcConverter);
            return true;
        }

        recordsRead = 0;
        return false;
    }

    private bool TryReadFlatBatchFast(Span<TElement> destination, out int recordsRead)
    {
        var descriptor = ColumnDescriptor;
        var maxDef = descriptor.MaxDefinitionLevel;

        switch (Source.Type)
        {
            case PhysicalType.Boolean:
            {
                var reader = (ColumnReader<bool>)Source;
                if (typeof(TElement) != typeof(bool) && typeof(TElement) != typeof(bool?))
                    break;
                recordsRead = reader.AdvanceFlatBatch(destination.Length, out var defs, out var valStart, out var valsRead);
                if (recordsRead == 0) return true;
                var src = reader.MaterializedValues.AsSpan(valStart, valsRead);
                var dst = destination.Slice(0, recordsRead);
                if (typeof(TElement) == typeof(bool))
                    CopyOrScatterRequired(src, defs, ReinterpretSpan<TElement, bool>(dst), maxDef);
                else
                    ScatterNullable(src, defs, ReinterpretSpan<TElement, bool?>(dst), maxDef, static v => v);
                return true;
            }
            case PhysicalType.Int32:
            {
                var reader = (ColumnReader<int>)Source;
                if (!IsFastInt32Target(descriptor))
                    break;
                recordsRead = reader.AdvanceFlatBatch(destination.Length, out var defs, out var valStart, out var valsRead);
                if (recordsRead == 0) return true;
                var src = reader.MaterializedValues.AsSpan(valStart, valsRead);
                var dst = destination.Slice(0, recordsRead);
                ReadInt32Batch(src, defs, dst, maxDef, descriptor);
                return true;
            }
            case PhysicalType.Int64:
            {
                var reader = (ColumnReader<long>)Source;
                if (!IsFastInt64Target(descriptor))
                    break;
                recordsRead = reader.AdvanceFlatBatch(destination.Length, out var defs, out var valStart, out var valsRead);
                if (recordsRead == 0) return true;
                var src = reader.MaterializedValues.AsSpan(valStart, valsRead);
                var dst = destination.Slice(0, recordsRead);
                ReadInt64Batch(src, defs, dst, maxDef, descriptor);
                return true;
            }
            case PhysicalType.Int96:
            {
                var reader = (ColumnReader<Int96>)Source;
                if (typeof(TElement) != typeof(Int96) && typeof(TElement) != typeof(Int96?))
                    break;
                recordsRead = reader.AdvanceFlatBatch(destination.Length, out var defs, out var valStart, out var valsRead);
                if (recordsRead == 0) return true;
                var src = reader.MaterializedValues.AsSpan(valStart, valsRead);
                var dst = destination.Slice(0, recordsRead);
                if (typeof(TElement) == typeof(Int96))
                    CopyOrScatterRequired(src, defs, ReinterpretSpan<TElement, Int96>(dst), maxDef);
                else
                    ScatterNullable(src, defs, ReinterpretSpan<TElement, Int96?>(dst), maxDef, static v => v);
                return true;
            }
            case PhysicalType.Float:
            {
                var reader = (ColumnReader<float>)Source;
                if (typeof(TElement) != typeof(float) && typeof(TElement) != typeof(float?))
                    break;
                recordsRead = reader.AdvanceFlatBatch(destination.Length, out var defs, out var valStart, out var valsRead);
                if (recordsRead == 0) return true;
                var src = reader.MaterializedValues.AsSpan(valStart, valsRead);
                var dst = destination.Slice(0, recordsRead);
                if (typeof(TElement) == typeof(float))
                    CopyOrScatterRequired(src, defs, ReinterpretSpan<TElement, float>(dst), maxDef);
                else
                    ScatterNullable(src, defs, ReinterpretSpan<TElement, float?>(dst), maxDef, static v => v);
                return true;
            }
            case PhysicalType.Double:
            {
                var reader = (ColumnReader<double>)Source;
                if (typeof(TElement) != typeof(double) && typeof(TElement) != typeof(double?))
                    break;
                recordsRead = reader.AdvanceFlatBatch(destination.Length, out var defs, out var valStart, out var valsRead);
                if (recordsRead == 0) return true;
                var src = reader.MaterializedValues.AsSpan(valStart, valsRead);
                var dst = destination.Slice(0, recordsRead);
                if (typeof(TElement) == typeof(double))
                    CopyOrScatterRequired(src, defs, ReinterpretSpan<TElement, double>(dst), maxDef);
                else
                    ScatterNullable(src, defs, ReinterpretSpan<TElement, double?>(dst), maxDef, static v => v);
                return true;
            }
            case PhysicalType.ByteArray:
            case PhysicalType.FixedLenByteArray:
            {
                var reader = (ColumnReader<byte[]>)Source;
                if (!IsFastBinaryTarget())
                    break;
                recordsRead = reader.AdvanceFlatBatch(destination.Length, out var defs, out var valStart, out var valsRead);
                if (recordsRead == 0) return true;
                var dst = destination.Slice(0, recordsRead);
                ReadBinaryBatch(reader, valStart, valsRead, defs, dst, maxDef, descriptor);
                return true;
            }
        }

        recordsRead = 0;
        return false;
    }

    private static bool IsFastInt32Target(ColumnDescriptor descriptor)
    {
        var t = typeof(TElement);
        if (t == typeof(int) || t == typeof(int?)
            || t == typeof(uint) || t == typeof(uint?)
            || t == typeof(short) || t == typeof(short?)
            || t == typeof(ushort) || t == typeof(ushort?)
            || t == typeof(sbyte) || t == typeof(sbyte?)
            || t == typeof(byte) || t == typeof(byte?)
            || t == typeof(Date) || t == typeof(Date?)
            || t == typeof(DateOnly) || t == typeof(DateOnly?)
            || t == typeof(DateTime) || t == typeof(DateTime?)
            || t == typeof(TimeSpan) || t == typeof(TimeSpan?)
            || t == typeof(TimeOnly) || t == typeof(TimeOnly?)
            || t == typeof(decimal) || t == typeof(decimal?))
        {
            return true;
        }
        return false;
    }

    private static bool IsFastInt64Target(ColumnDescriptor descriptor)
    {
        var t = typeof(TElement);
        if (t == typeof(long) || t == typeof(long?)
            || t == typeof(ulong) || t == typeof(ulong?)
            || t == typeof(DateTimeNanos) || t == typeof(DateTimeNanos?)
            || t == typeof(TimeSpanNanos) || t == typeof(TimeSpanNanos?)
            || t == typeof(decimal) || t == typeof(decimal?))
        {
            return true;
        }
        if ((t == typeof(DateTime) || t == typeof(DateTime?)
            || t == typeof(TimeSpan) || t == typeof(TimeSpan?)
            || t == typeof(TimeOnly) || t == typeof(TimeOnly?))
            && descriptor.Unit is TimeUnit.Millis or TimeUnit.Micros)
        {
            return true;
        }
        return false;
    }

    private static bool IsFastBinaryTarget()
    {
        var t = typeof(TElement);
        return t == typeof(string)
            || t == typeof(byte[])
            || t == typeof(Guid) || t == typeof(Guid?)
            || t == typeof(Half) || t == typeof(Half?)
            || t == typeof(decimal) || t == typeof(decimal?);
    }

    private static void ReadInt32Batch(
        ReadOnlySpan<int> src,
        ReadOnlySpan<short> defs,
        Span<TElement> dst,
        short maxDef,
        ColumnDescriptor descriptor)
    {
        if (typeof(TElement) == typeof(int))
            CopyOrScatterRequired(src, defs, ReinterpretSpan<TElement, int>(dst), maxDef);
        else if (typeof(TElement) == typeof(int?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, int?>(dst), maxDef, static v => v);
        else if (typeof(TElement) == typeof(uint))
            CopyOrScatterRequired(MemoryMarshal.Cast<int, uint>(src), defs, ReinterpretSpan<TElement, uint>(dst), maxDef);
        else if (typeof(TElement) == typeof(uint?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, uint?>(dst), maxDef, static v => unchecked((uint)v));
        else if (typeof(TElement) == typeof(short))
            ConvertRequired(src, defs, ReinterpretSpan<TElement, short>(dst), maxDef, static v => checked((short)v));
        else if (typeof(TElement) == typeof(short?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, short?>(dst), maxDef, static v => checked((short)v));
        else if (typeof(TElement) == typeof(ushort))
            ConvertRequired(src, defs, ReinterpretSpan<TElement, ushort>(dst), maxDef, static v => checked((ushort)v));
        else if (typeof(TElement) == typeof(ushort?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, ushort?>(dst), maxDef, static v => checked((ushort)v));
        else if (typeof(TElement) == typeof(sbyte))
            ConvertRequired(src, defs, ReinterpretSpan<TElement, sbyte>(dst), maxDef, static v => checked((sbyte)v));
        else if (typeof(TElement) == typeof(sbyte?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, sbyte?>(dst), maxDef, static v => checked((sbyte)v));
        else if (typeof(TElement) == typeof(byte))
            ConvertRequired(src, defs, ReinterpretSpan<TElement, byte>(dst), maxDef, static v => checked((byte)v));
        else if (typeof(TElement) == typeof(byte?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, byte?>(dst), maxDef, static v => checked((byte)v));
        else if (typeof(TElement) == typeof(Date))
            CopyOrScatterRequired(MemoryMarshal.Cast<int, Date>(src), defs, ReinterpretSpan<TElement, Date>(dst), maxDef);
        else if (typeof(TElement) == typeof(Date?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, Date?>(dst), maxDef, static v => new Date(v));
        else if (typeof(TElement) == typeof(DateOnly))
            ConvertRequired(src, defs, ReinterpretSpan<TElement, DateOnly>(dst), maxDef, LogicalRead.ToDateOnly);
        else if (typeof(TElement) == typeof(DateOnly?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, DateOnly?>(dst), maxDef, LogicalRead.ToDateOnly);
        else if (typeof(TElement) == typeof(DateTime))
            ConvertRequired(src, defs, ReinterpretSpan<TElement, DateTime>(dst), maxDef, static v => new Date(v).DateTime);
        else if (typeof(TElement) == typeof(DateTime?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, DateTime?>(dst), maxDef, static v => new Date(v).DateTime);
        else if (typeof(TElement) == typeof(TimeSpan))
            ConvertRequired(src, defs, ReinterpretSpan<TElement, TimeSpan>(dst), maxDef, LogicalRead.ToTimeSpanMillis);
        else if (typeof(TElement) == typeof(TimeSpan?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, TimeSpan?>(dst), maxDef, LogicalRead.ToTimeSpanMillis);
        else if (typeof(TElement) == typeof(TimeOnly))
            ConvertRequired(src, defs, ReinterpretSpan<TElement, TimeOnly>(dst), maxDef, LogicalRead.ToTimeOnlyMillis);
        else if (typeof(TElement) == typeof(TimeOnly?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, TimeOnly?>(dst), maxDef, LogicalRead.ToTimeOnlyMillis);
        else if (typeof(TElement) == typeof(decimal))
        {
            var scale = descriptor.TypeScale;
            ConvertRequired(src, defs, ReinterpretSpan<TElement, decimal>(dst), maxDef, v => DecimalConverter.ScaleDecimal(v, scale));
        }
        else if (typeof(TElement) == typeof(decimal?))
        {
            var scale = descriptor.TypeScale;
            ScatterNullable(src, defs, ReinterpretSpan<TElement, decimal?>(dst), maxDef, v => DecimalConverter.ScaleDecimal(v, scale));
        }
    }

    private static void ReadInt64Batch(
        ReadOnlySpan<long> src,
        ReadOnlySpan<short> defs,
        Span<TElement> dst,
        short maxDef,
        ColumnDescriptor descriptor)
    {
        if (typeof(TElement) == typeof(long))
            CopyOrScatterRequired(src, defs, ReinterpretSpan<TElement, long>(dst), maxDef);
        else if (typeof(TElement) == typeof(long?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, long?>(dst), maxDef, static v => v);
        else if (typeof(TElement) == typeof(ulong))
            CopyOrScatterRequired(MemoryMarshal.Cast<long, ulong>(src), defs, ReinterpretSpan<TElement, ulong>(dst), maxDef);
        else if (typeof(TElement) == typeof(ulong?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, ulong?>(dst), maxDef, static v => unchecked((ulong)v));
        else if (typeof(TElement) == typeof(DateTimeNanos))
            CopyOrScatterRequired(MemoryMarshal.Cast<long, DateTimeNanos>(src), defs, ReinterpretSpan<TElement, DateTimeNanos>(dst), maxDef);
        else if (typeof(TElement) == typeof(DateTimeNanos?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, DateTimeNanos?>(dst), maxDef, static v => new DateTimeNanos(v));
        else if (typeof(TElement) == typeof(TimeSpanNanos))
            CopyOrScatterRequired(MemoryMarshal.Cast<long, TimeSpanNanos>(src), defs, ReinterpretSpan<TElement, TimeSpanNanos>(dst), maxDef);
        else if (typeof(TElement) == typeof(TimeSpanNanos?))
            ScatterNullable(src, defs, ReinterpretSpan<TElement, TimeSpanNanos?>(dst), maxDef, static v => new TimeSpanNanos(v));
        else if (typeof(TElement) == typeof(DateTime))
        {
            var kind = descriptor.Adjusted ? DateTimeKind.Utc : DateTimeKind.Unspecified;
            var ticksPerUnit = descriptor.Unit == TimeUnit.Millis ? TimeSpan.TicksPerMillisecond : 10L;
            ConvertRequired(src, defs, ReinterpretSpan<TElement, DateTime>(dst), maxDef,
                v => new DateTime(checked(DateTime.UnixEpoch.Ticks + v * ticksPerUnit), kind));
        }
        else if (typeof(TElement) == typeof(DateTime?))
        {
            var kind = descriptor.Adjusted ? DateTimeKind.Utc : DateTimeKind.Unspecified;
            var ticksPerUnit = descriptor.Unit == TimeUnit.Millis ? TimeSpan.TicksPerMillisecond : 10L;
            ScatterNullable(src, defs, ReinterpretSpan<TElement, DateTime?>(dst), maxDef,
                v => new DateTime(checked(DateTime.UnixEpoch.Ticks + v * ticksPerUnit), kind));
        }
        else if (typeof(TElement) == typeof(TimeSpan))
        {
            var ticksPerUnit = descriptor.Unit == TimeUnit.Millis ? TimeSpan.TicksPerMillisecond : 10L;
            ConvertRequired(src, defs, ReinterpretSpan<TElement, TimeSpan>(dst), maxDef,
                v => TimeSpan.FromTicks(checked(v * ticksPerUnit)));
        }
        else if (typeof(TElement) == typeof(TimeSpan?))
        {
            var ticksPerUnit = descriptor.Unit == TimeUnit.Millis ? TimeSpan.TicksPerMillisecond : 10L;
            ScatterNullable(src, defs, ReinterpretSpan<TElement, TimeSpan?>(dst), maxDef,
                v => TimeSpan.FromTicks(checked(v * ticksPerUnit)));
        }
        else if (typeof(TElement) == typeof(TimeOnly))
        {
            var ticksPerUnit = descriptor.Unit == TimeUnit.Millis ? TimeSpan.TicksPerMillisecond : 10L;
            ConvertRequired(src, defs, ReinterpretSpan<TElement, TimeOnly>(dst), maxDef,
                v => new TimeOnly(checked(v * ticksPerUnit)));
        }
        else if (typeof(TElement) == typeof(TimeOnly?))
        {
            var ticksPerUnit = descriptor.Unit == TimeUnit.Millis ? TimeSpan.TicksPerMillisecond : 10L;
            ScatterNullable(src, defs, ReinterpretSpan<TElement, TimeOnly?>(dst), maxDef,
                v => new TimeOnly(checked(v * ticksPerUnit)));
        }
        else if (typeof(TElement) == typeof(decimal))
        {
            var scale = descriptor.TypeScale;
            ConvertRequired(src, defs, ReinterpretSpan<TElement, decimal>(dst), maxDef, v => DecimalConverter.ScaleDecimal(v, scale));
        }
        else if (typeof(TElement) == typeof(decimal?))
        {
            var scale = descriptor.TypeScale;
            ScatterNullable(src, defs, ReinterpretSpan<TElement, decimal?>(dst), maxDef, v => DecimalConverter.ScaleDecimal(v, scale));
        }
    }

    private static void ReadBinaryBatch(
        ColumnReader<byte[]> reader,
        int valueStart,
        int valuesRead,
        ReadOnlySpan<short> defs,
        Span<TElement> dst,
        short maxDef,
        ColumnDescriptor descriptor)
    {
        var payload = reader.RawBytePayload;
        var offsets = reader.RawByteOffsets;
        var fixedLen = reader.RawFixedLength;

        if (typeof(TElement) == typeof(string))
        {
            var strDst = ReinterpretSpan<TElement, string>(dst);
            if (payload != null)
            {
                if (offsets != null)
                {
                    ReadVariableLengthStrings(payload, offsets, valueStart, valuesRead, defs, strDst, maxDef);
                }
                else if (defs.IsEmpty || maxDef == 0)
                {
                    for (var i = 0; i < strDst.Length; ++i)
                    {
                        var idx = valueStart + i;
                        strDst[i] = fixedLen <= 0 ? string.Empty : TextEncoding.UTF8.GetString(payload, idx * fixedLen, fixedLen);
                    }
                }
                else
                {
                    var valIdx = valueStart;
                    for (var i = 0; i < defs.Length; ++i)
                    {
                        if (defs[i] == maxDef)
                        {
                            var idx = valIdx++;
                            strDst[i] = fixedLen <= 0 ? string.Empty : TextEncoding.UTF8.GetString(payload, idx * fixedLen, fixedLen);
                        }
                        else
                        {
                            strDst[i] = null!;
                        }
                    }
                }
                return;
            }

            var mat = reader.MaterializedValues.AsSpan(valueStart, valuesRead);
            if (defs.IsEmpty || maxDef == 0)
            {
                for (var i = 0; i < strDst.Length; ++i) strDst[i] = TextEncoding.UTF8.GetString(mat[i]);
            }
            else
            {
                var v = 0;
                for (var i = 0; i < defs.Length; ++i)
                    strDst[i] = defs[i] == maxDef ? TextEncoding.UTF8.GetString(mat[v++]) : null!;
            }
            return;
        }

        if (typeof(TElement) == typeof(byte[]))
        {
            var byteDst = ReinterpretSpan<TElement, byte[]>(dst);
            if (defs.IsEmpty || maxDef == 0)
            {
                for (var i = 0; i < byteDst.Length; ++i)
                    byteDst[i] = reader.GetByteSliceAt(valueStart + i);
            }
            else
            {
                var v = valueStart;
                for (var i = 0; i < defs.Length; ++i)
                    byteDst[i] = defs[i] == maxDef ? reader.GetByteSliceAt(v++) : null!;
            }
            return;
        }

        if (typeof(TElement) == typeof(Guid) || typeof(TElement) == typeof(Guid?))
        {
            ReadBinarySpanValues(
                reader,
                valueStart,
                valuesRead,
                defs,
                dst,
                maxDef,
                static span =>
                {
                    if (span.Length != 16) throw new ParquetException("A UUID value must contain exactly 16 bytes.");
                    return new Guid(span, bigEndian: true);
                });
            return;
        }

        if (typeof(TElement) == typeof(Half) || typeof(TElement) == typeof(Half?))
        {
            ReadBinarySpanValues(
                reader,
                valueStart,
                valuesRead,
                defs,
                dst,
                maxDef,
                static span =>
                {
                    if (span.Length != 2) throw new ParquetException("A Float16 value must contain exactly 2 bytes.");
                    return BinaryPrimitives.ReadHalfLittleEndian(span);
                });
            return;
        }

        if (typeof(TElement) == typeof(decimal) || typeof(TElement) == typeof(decimal?))
        {
            var scale = descriptor.TypeScale;
            ReadBinarySpanValues(
                reader,
                valueStart,
                valuesRead,
                defs,
                dst,
                maxDef,
                span => DecimalConverter.ReadDecimal(span, scale));
        }
    }

    private static void ReadVariableLengthStrings(
        byte[] payload,
        int[] offsets,
        int valueIndex,
        int valuesRead,
        ReadOnlySpan<short> definitions,
        Span<string> destination,
        short maxDefinitionLevel)
    {
        const int cacheBits = 9;
        const int cacheSize = 1 << cacheBits;
        const int sampleSize = 256;
        const int minimumHits = sampleSize / 8;
        const int maxCachedBytes = 128;

        Span<(int ValueIndex, int RowPlusOne)> cache = valuesRead >= sampleSize
            ? stackalloc (int, int)[cacheSize]
            : [];
        cache.Clear();
        var sampled = 0;
        var hits = 0;
        var checkDefinitions = valuesRead != destination.Length;
        for (var row = 0; row < destination.Length; ++row)
        {
            if (checkDefinitions && definitions[row] != maxDefinitionLevel)
            {
                destination[row] = null!;
                continue;
            }

            var index = valueIndex++;
            var start = offsets[index];
            var length = offsets[index + 1] - start;
            if (cache.IsEmpty || length <= 0 || length > maxCachedBytes)
            {
                destination[row] = length == 0 ? string.Empty : TextEncoding.UTF8.GetString(payload, start, length);
                continue;
            }

            var bytes = payload.AsSpan(start, length);
            var key = length >= sizeof(uint)
                ? unchecked(BinaryPrimitives.ReadUInt32LittleEndian(bytes) * 31)
                    ^ BinaryPrimitives.ReadUInt32LittleEndian(bytes[^sizeof(uint)..])
                : (uint)(bytes[0] | bytes[length / 2] << 8 | bytes[^1] << 16);
            var bucket = (int)(unchecked((key ^ (uint)length) * 0x9E3779B9u) >> (32 - cacheBits));
            ref var entry = ref cache[bucket];
            var hit = entry.RowPlusOne != 0 && MatchesCachedString(bytes, payload, offsets, entry.ValueIndex);
            if (!hit && entry.RowPlusOne != 0)
            {
                // Strings that share both ends may still differ in the middle.
                var middle = length >= sizeof(uint)
                    ? BinaryPrimitives.ReadUInt32LittleEndian(bytes[((length - sizeof(uint)) / 2)..])
                    : key;
                var step = (int)(unchecked(middle * 0x9E3779B9u) >> (33 - cacheBits)) + 1;
                entry = ref cache[(bucket + step) & (cacheSize - 1)];
                hit = entry.RowPlusOne != 0 && MatchesCachedString(bytes, payload, offsets, entry.ValueIndex);
            }
            if (hit)
            {
                destination[row] = destination[entry.RowPlusOne - 1];
                ++hits;
            }
            else
            {
                destination[row] = TextEncoding.UTF8.GetString(bytes);
                entry = (index, row + 1);
            }

            if (++sampled == sampleSize)
            {
                if (hits < minimumHits) cache = [];
                sampled = hits = 0;
            }
        }
    }

    private static bool MatchesCachedString(ReadOnlySpan<byte> bytes, byte[] payload, int[] offsets, int valueIndex)
    {
        var start = offsets[valueIndex];
        return bytes.SequenceEqual(payload.AsSpan(start, offsets[valueIndex + 1] - start));
    }

    private delegate TValue SpanValueDecoder<out TValue>(ReadOnlySpan<byte> bytes);

    private static void ReadBinarySpanValues<TValue>(
        ColumnReader<byte[]> reader,
        int valueStart,
        int valuesRead,
        ReadOnlySpan<short> defs,
        Span<TElement> dst,
        short maxDef,
        SpanValueDecoder<TValue> decoder)
        where TValue : struct
    {
        var payload = reader.RawBytePayload;
        var offsets = reader.RawByteOffsets;
        var fixedLen = reader.RawFixedLength;

        if (typeof(TElement) == typeof(TValue))
        {
            if (maxDef > 0 && valuesRead < dst.Length)
                throw new ParquetException("A null Parquet value cannot be converted to a non-nullable type.");
            var typedDst = ReinterpretSpan<TElement, TValue>(dst);
            if (payload != null)
            {
                if (offsets != null)
                {
                    for (var i = 0; i < typedDst.Length; ++i)
                    {
                        var idx = valueStart + i;
                        var start = offsets[idx];
                        typedDst[i] = decoder(payload.AsSpan(start, offsets[idx + 1] - start));
                    }
                }
                else
                {
                    for (var i = 0; i < typedDst.Length; ++i)
                    {
                        var idx = valueStart + i;
                        typedDst[i] = decoder(payload.AsSpan(idx * fixedLen, fixedLen));
                    }
                }
            }
            else
            {
                var mat = reader.MaterializedValues.AsSpan(valueStart, valuesRead);
                for (var i = 0; i < typedDst.Length; ++i) typedDst[i] = decoder(mat[i]);
            }
        }
        else
        {
            var nullableDst = ReinterpretSpan<TElement, TValue?>(dst);
            if (defs.IsEmpty || maxDef == 0)
            {
                if (payload != null)
                {
                    if (offsets != null)
                    {
                        for (var i = 0; i < nullableDst.Length; ++i)
                        {
                            var idx = valueStart + i;
                            var start = offsets[idx];
                            nullableDst[i] = decoder(payload.AsSpan(start, offsets[idx + 1] - start));
                        }
                    }
                    else
                    {
                        for (var i = 0; i < nullableDst.Length; ++i)
                        {
                            var idx = valueStart + i;
                            nullableDst[i] = decoder(payload.AsSpan(idx * fixedLen, fixedLen));
                        }
                    }
                }
                else
                {
                    var mat = reader.MaterializedValues.AsSpan(valueStart, valuesRead);
                    for (var i = 0; i < nullableDst.Length; ++i) nullableDst[i] = decoder(mat[i]);
                }
            }
            else
            {
                var valIdx = valueStart;
                if (payload != null)
                {
                    if (offsets != null)
                    {
                        for (var i = 0; i < defs.Length; ++i)
                        {
                            if (defs[i] == maxDef)
                            {
                                var start = offsets[valIdx];
                                var len = offsets[valIdx + 1] - start;
                                ++valIdx;
                                nullableDst[i] = decoder(payload.AsSpan(start, len));
                            }
                            else
                            {
                                nullableDst[i] = null;
                            }
                        }
                    }
                    else
                    {
                        for (var i = 0; i < defs.Length; ++i)
                        {
                            if (defs[i] == maxDef)
                            {
                                var idx = valIdx++;
                                nullableDst[i] = decoder(payload.AsSpan(idx * fixedLen, fixedLen));
                            }
                            else
                            {
                                nullableDst[i] = null;
                            }
                        }
                    }
                }
                else
                {
                    var mat = reader.MaterializedValues;
                    for (var i = 0; i < defs.Length; ++i)
                    {
                        nullableDst[i] = defs[i] == maxDef ? decoder(mat[valIdx++]) : null;
                    }
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Span<TTo> ReinterpretSpan<TFrom, TTo>(Span<TFrom> span) =>
        MemoryMarshal.CreateSpan(ref Unsafe.As<TFrom, TTo>(ref MemoryMarshal.GetReference(span)), span.Length);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyOrScatterRequired<T>(
        ReadOnlySpan<T> src,
        ReadOnlySpan<short> defs,
        Span<T> dst,
        short maxDef)
    {
        if (maxDef > 0 && src.Length < dst.Length)
            throw new ParquetException("A null Parquet value cannot be converted to a non-nullable type.");
        src.CopyTo(dst);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ConvertRequired<TSrc, TDst>(
        ReadOnlySpan<TSrc> src,
        ReadOnlySpan<short> defs,
        Span<TDst> dst,
        short maxDef,
        Func<TSrc, TDst> converter)
    {
        if (maxDef > 0 && src.Length < dst.Length)
            throw new ParquetException("A null Parquet value cannot be converted to a non-nullable type.");
        for (var i = 0; i < dst.Length; ++i)
        {
            dst[i] = converter(src[i]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ScatterNullable<TSrc, TDst>(
        ReadOnlySpan<TSrc> src,
        ReadOnlySpan<short> defs,
        Span<TDst?> dst,
        short maxDef,
        Func<TSrc, TDst> converter)
        where TDst : struct
    {
        if (defs.IsEmpty || maxDef == 0)
        {
            for (var i = 0; i < dst.Length; ++i)
            {
                dst[i] = converter(src[i]);
            }
            return;
        }

        var v = 0;
        for (var i = 0; i < defs.Length; ++i)
        {
            dst[i] = defs[i] == maxDef ? converter(src[v++]) : null;
        }
    }

    private static void ConvertBatch<TPhysical>(
        ReadOnlySpan<TPhysical> src,
        ReadOnlySpan<short> defs,
        Span<TElement> dst,
        short maxDef,
        Func<TPhysical, TElement> converter)
    {
        if (defs.IsEmpty || maxDef == 0)
        {
            for (var i = 0; i < dst.Length; ++i)
            {
                dst[i] = converter(src[i]);
            }
            return;
        }

        if (!IsNullableElementType && src.Length < dst.Length)
            throw new ParquetException("A null Parquet value cannot be converted to a non-nullable type.");

        var v = 0;
        for (var i = 0; i < defs.Length; ++i)
        {
            dst[i] = defs[i] == maxDef ? converter(src[v++]) : default!;
        }
    }

    private static readonly bool IsNullableElementType =
        !typeof(TElement).IsValueType || Nullable.GetUnderlyingType(typeof(TElement)) != null;

    private readonly NestedValue? _nested;
}
