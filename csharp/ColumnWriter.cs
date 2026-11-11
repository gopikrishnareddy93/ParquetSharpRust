using System;
using System.Reflection;

namespace ParquetSharpRust;

public class ColumnWriter : IDisposable
{
    internal ColumnWriter(ParquetFileWriter fileWriter, ulong generation, int columnIndex, Column column, ColumnDescriptor descriptor,
        LogicalTypeFactory logicalTypeFactory, LogicalWriteConverterFactory logicalWriteConverterFactory)
    {
        _delegateSource = null;
        _fileWriter = fileWriter;
        _generation = generation;
        ColumnIndex = columnIndex;
        _logicalType = column.LogicalSystemType;
        Descriptor = descriptor;
        LogicalTypeFactory = logicalTypeFactory;
        LogicalWriteConverterFactory = logicalWriteConverterFactory;
    }

    protected ColumnWriter(ColumnWriter source)
    {
        _delegateSource = source ?? throw new ArgumentNullException(nameof(source));
        _fileWriter = source._fileWriter;
        _generation = source._generation;
        ColumnIndex = source.ColumnIndex;
        _logicalType = source._logicalType;
        Descriptor = source.Descriptor;
        LogicalTypeFactory = source.LogicalTypeFactory;
        LogicalWriteConverterFactory = source.LogicalWriteConverterFactory;
    }

    public virtual int ColumnIndex { get; }

    public virtual ColumnDescriptor ColumnDescriptor => Descriptor;

    public virtual PhysicalType Type => Descriptor.PhysicalType;

    public virtual WriterProperties WriterProperties => _fileWriter.WriterProperties;

    public virtual long RowWritten => _delegateSource?.RowWritten ?? _rowWritten;
    public virtual Type ElementType => _delegateSource?.ElementType ?? _logicalType;
    public virtual LogicalTypeFactory LogicalTypeFactory { get; }
    public virtual LogicalWriteConverterFactory LogicalWriteConverterFactory { get; }

    public virtual TReturn Apply<TReturn>(IColumnWriterVisitor<TReturn> visitor)
    {
        ThrowIfUnavailable();
        if (visitor == null) throw new ArgumentNullException(nameof(visitor));
        return Descriptor.PhysicalType switch
        {
            PhysicalType.Boolean => visitor.OnColumnWriter(new ColumnWriter<bool>(this)),
            PhysicalType.Int32 => visitor.OnColumnWriter(new ColumnWriter<int>(this)),
            PhysicalType.Int64 => visitor.OnColumnWriter(new ColumnWriter<long>(this)),
            PhysicalType.Float => visitor.OnColumnWriter(new ColumnWriter<float>(this)),
            PhysicalType.Double => visitor.OnColumnWriter(new ColumnWriter<double>(this)),
            PhysicalType.ByteArray or PhysicalType.FixedLenByteArray =>
                visitor.OnColumnWriter(new ColumnWriter<byte[]>(this)),
            _ => throw new NotSupportedException($"Physical type {Descriptor.PhysicalType} is not supported by the typed writer.")
        };
    }

    public LogicalColumnWriter LogicalWriter(int bufferLength = 4096)
    {
        if (Descriptor.SchemaNode.Parent?.Parent != null)
        {
            ValidateWriter(bufferLength);
            var elementType = Descriptor.GetSystemTypes(LogicalTypeFactory, null, Descriptor.HasOptionalGroups).Item3;
            return (LogicalColumnWriter)Activator.CreateInstance(
                typeof(LogicalColumnWriter<>).MakeGenericType(elementType),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { this, bufferLength }, null)!;
        }
        var type = Descriptor.Type;
        if (type == typeof(bool)) return Value<bool>();
        if (type == typeof(sbyte)) return Value<sbyte>();
        if (type == typeof(byte)) return Value<byte>();
        if (type == typeof(short)) return Value<short>();
        if (type == typeof(ushort)) return Value<ushort>();
        if (type == typeof(int)) return Value<int>();
        if (type == typeof(uint)) return Value<uint>();
        if (type == typeof(long)) return Value<long>();
        if (type == typeof(ulong)) return Value<ulong>();
        if (type == typeof(float)) return Value<float>();
        if (type == typeof(double)) return Value<double>();
        if (type == typeof(Half)) return Value<Half>();
        if (type == typeof(Guid)) return Value<Guid>();
        if (type == typeof(decimal)) return Value<decimal>();
        if (type == typeof(DateTime)) return Value<DateTime>();
        if (type == typeof(DateTimeNanos)) return Value<DateTimeNanos>();
        if (type == typeof(TimeSpan)) return Value<TimeSpan>();
        if (type == typeof(TimeSpanNanos)) return Value<TimeSpanNanos>();
        if (type == typeof(DateOnly)) return Value<DateOnly>();
        if (type == typeof(TimeOnly)) return Value<TimeOnly>();
        if (type == typeof(string)) return LogicalWriter<string>(bufferLength);
        if (type == typeof(byte[])) return LogicalWriter<byte[]>(bufferLength);
        throw new NotSupportedException($"Unsupported logical type {type}.");

        LogicalColumnWriter Value<T>() where T : struct => Descriptor.Nullable
            ? LogicalWriter<T?>(bufferLength)
            : LogicalWriter<T>(bufferLength);
    }

    public LogicalColumnWriter<TElement> LogicalWriter<TElement>(int bufferLength = 4096)
    {
        ValidateWriter(bufferLength);
        var expected = Descriptor.GetSystemTypes(LogicalTypeFactory, null, useNesting: true).Item3;
        var flat = Descriptor.GetSystemTypes(LogicalTypeFactory, null, useNesting: false).Item3;
        if (Descriptor.HasOptionalGroups && typeof(TElement) != expected)
            throw new InvalidCastException($"Optional groups require the nested element type {expected}.");
        if (typeof(TElement) != _logicalType && typeof(TElement) != expected && typeof(TElement) != flat
            || Descriptor.MaxRepetitionLevel > 0 && typeof(TElement) != expected && typeof(TElement) != flat)
        {
            throw new InvalidCastException($"Column {ColumnIndex} requires {_logicalType}, not {typeof(TElement)}.");
        }
        return new LogicalColumnWriter<TElement>(this, bufferLength);
    }

    public LogicalColumnWriter<TElement> LogicalWriterOverride<TElement>(int bufferLength = 4096)
    {
        ValidateWriter(bufferLength);
        if (Descriptor.HasOptionalGroups)
            throw new NotSupportedException("Optional groups require a typed Nested<T> logical writer.");
        if (!LogicalTypeFactory.TryGetParquetTypes(typeof(TElement), out var mapping)
            || mapping.Item3 != Descriptor.PhysicalType)
        {
            throw new InvalidCastException(
                $"Column {ColumnIndex} with physical type {Descriptor.PhysicalType} cannot be written as {typeof(TElement)}.");
        }
        return new LogicalColumnWriter<TElement>(this, bufferLength);
    }

    private void ValidateWriter(int bufferLength)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnWriter));
        if (_closed) throw new InvalidOperationException("The column writer is closed.");
        if (bufferLength <= 0) throw new ArgumentOutOfRangeException(nameof(bufferLength));
    }

    internal void WriteBatch(ReadOnlySpan<byte> values, int physicalCount, ReadOnlySpan<short> levels,
        ReadOnlySpan<short> repetitions = default)
    {
        if (_delegateSource != null)
        {
            _delegateSource.WriteBatch(values, physicalCount, levels, repetitions);
            return;
        }
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnWriter));
        if (_closed) throw new InvalidOperationException("The column writer is closed.");
        _fileWriter.WriteBatch(_generation, ColumnIndex, values, physicalCount, levels, repetitions);
        var rows = levels.IsEmpty ? physicalCount : levels.Length;
        if (!repetitions.IsEmpty)
        {
            rows = 0;
            foreach (var level in repetitions) if (level == 0) ++rows;
        }
        _rowWritten = checked(_rowWritten + rows);
    }

    public virtual long Close()
    {
        if (_delegateSource != null) return _delegateSource.Close();
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnWriter));
        if (_closed) return _closeResult;
        _closeResult = _fileWriter.CloseColumn(_generation, ColumnIndex);
        _closed = true;
        return _closeResult;
    }

    internal ColumnDescriptor Descriptor { get; }
    internal void Fault()
    {
        if (_delegateSource != null) _delegateSource.Fault();
        else _fileWriter.Fault();
    }

    internal void BeginWrite()
    {
        if (_delegateSource != null)
        {
            _delegateSource.BeginWrite();
            return;
        }
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnWriter));
        if (_closed) throw new InvalidOperationException("The column writer is closed.");
        _fileWriter.BeginWrite(_generation, ColumnIndex);
    }

    internal void EndWrite()
    {
        if (_delegateSource != null) _delegateSource.EndWrite();
        else _fileWriter.EndWrite();
    }

    public virtual void Dispose()
    {
        if (_delegateSource != null)
        {
            _delegateSource.Dispose();
            return;
        }
        _disposed = true;
    }

    private readonly ParquetFileWriter _fileWriter;
    private readonly ulong _generation;
    private readonly Type _logicalType;
    private readonly ColumnWriter? _delegateSource;
    private long _rowWritten;
    private long _closeResult;
    private bool _closed;
    private bool _disposed;

    protected void ThrowIfUnavailable()
    {
        if (_delegateSource != null)
        {
            _delegateSource.ThrowIfUnavailable();
            return;
        }
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnWriter));
        if (_closed) throw new InvalidOperationException("The column writer is closed.");
    }
}
