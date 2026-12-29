using System;
using System.Threading;
using System.Reflection;

namespace ParquetSharpRust;

public class ColumnWriter : IDisposable
{
    internal static ColumnWriter Create(
        ParquetFileWriter fileWriter,
        ulong generation,
        int columnIndex,
        Column column,
        ColumnDescriptor descriptor,
        LogicalTypeFactory logicalTypeFactory,
        LogicalWriteConverterFactory logicalWriteConverterFactory,
        bool hasExplicitColumnType = true)
    {
        var baseWriter = new ColumnWriter(
            fileWriter, generation, columnIndex, column, descriptor,
            logicalTypeFactory, logicalWriteConverterFactory, hasExplicitColumnType);
        return descriptor.PhysicalType switch
        {
            PhysicalType.Boolean => new ColumnWriter<bool>(baseWriter),
            PhysicalType.Int32 => new ColumnWriter<int>(baseWriter),
            PhysicalType.Int64 => new ColumnWriter<long>(baseWriter),
            PhysicalType.Int96 => new ColumnWriter<Int96>(baseWriter),
            PhysicalType.Float => new ColumnWriter<float>(baseWriter),
            PhysicalType.Double => new ColumnWriter<double>(baseWriter),
            PhysicalType.ByteArray => baseWriter.ResolvePhysicalSystemType() == typeof(ByteArray)
                ? new ColumnWriter<ByteArray>(baseWriter)
                : new ColumnWriter<byte[]>(baseWriter),
            PhysicalType.FixedLenByteArray => baseWriter.ResolvePhysicalSystemType() == typeof(FixedLenByteArray)
                ? new ColumnWriter<FixedLenByteArray>(baseWriter)
                : new ColumnWriter<byte[]>(baseWriter),
            _ => baseWriter
        };
    }

    internal ColumnWriter(ParquetFileWriter fileWriter, ulong generation, int columnIndex, Column column, ColumnDescriptor descriptor,
        LogicalTypeFactory logicalTypeFactory, LogicalWriteConverterFactory logicalWriteConverterFactory,
        bool hasExplicitColumnType = true)
    {
        _delegateSource = null;
        _fileWriter = fileWriter;
        _generation = generation;
        ColumnIndex = columnIndex;
        _logicalType = column.LogicalSystemType;
        _columnLogicalTypeOverride = hasExplicitColumnType ? column.LogicalSystemType : null;
        Descriptor = descriptor;
        _logicalTypeFactory = logicalTypeFactory;
        _logicalWriteConverterFactory = logicalWriteConverterFactory;
    }

    protected ColumnWriter(ColumnWriter source)
    {
        _delegateSource = source ?? throw new ArgumentNullException(nameof(source));
        _fileWriter = source._fileWriter;
        _generation = source._generation;
        ColumnIndex = source.ColumnIndex;
        _logicalType = source._logicalType;
        _columnLogicalTypeOverride = source._columnLogicalTypeOverride;
        Descriptor = source.Descriptor;
        _logicalTypeFactory = source._logicalTypeFactory;
        _logicalWriteConverterFactory = source._logicalWriteConverterFactory;
    }

    public virtual int ColumnIndex { get; }

    public virtual ColumnDescriptor ColumnDescriptor => Descriptor;

    public virtual PhysicalType Type => Descriptor.PhysicalType;

    public virtual WriterProperties WriterProperties => _fileWriter.WriterProperties;

    public virtual long RowWritten => _delegateSource?.RowWritten ?? _rowWritten;
    public virtual Type ElementType => _delegateSource?.ElementType ?? _logicalType;
    public virtual LogicalTypeFactory LogicalTypeFactory => _fileWriter.LogicalTypeFactory ?? _logicalTypeFactory;
    public virtual LogicalWriteConverterFactory LogicalWriteConverterFactory =>
        _fileWriter.LogicalWriteConverterFactory ?? _logicalWriteConverterFactory;

    public virtual TReturn Apply<TReturn>(IColumnWriterVisitor<TReturn> visitor)
    {
        ThrowIfUnavailable();
        if (visitor == null) throw new ArgumentNullException(nameof(visitor));
        return Descriptor.PhysicalType switch
        {
            PhysicalType.Boolean => visitor.OnColumnWriter(new ColumnWriter<bool>(this)),
            PhysicalType.Int32 => visitor.OnColumnWriter(new ColumnWriter<int>(this)),
            PhysicalType.Int64 => visitor.OnColumnWriter(new ColumnWriter<long>(this)),
            PhysicalType.Int96 => visitor.OnColumnWriter(new ColumnWriter<Int96>(this)),
            PhysicalType.Float => visitor.OnColumnWriter(new ColumnWriter<float>(this)),
            PhysicalType.Double => visitor.OnColumnWriter(new ColumnWriter<double>(this)),
            PhysicalType.ByteArray => ResolvePhysicalSystemType() == typeof(ByteArray)
                ? visitor.OnColumnWriter(new ColumnWriter<ByteArray>(this))
                : visitor.OnColumnWriter(new ColumnWriter<byte[]>(this)),
            PhysicalType.FixedLenByteArray => ResolvePhysicalSystemType() == typeof(FixedLenByteArray)
                ? visitor.OnColumnWriter(new ColumnWriter<FixedLenByteArray>(this))
                : visitor.OnColumnWriter(new ColumnWriter<byte[]>(this)),
            _ => throw new NotSupportedException($"Physical type {Descriptor.PhysicalType} is not supported by the typed writer.")
        };
    }

    public LogicalColumnWriter LogicalWriter(int bufferLength = 4096)
    {
        ValidateWriter(bufferLength);
        return LogicalColumnWriter.From(this, bufferLength);
    }

    internal Type ResolveLogicalElementType()
    {
        if (!Descriptor.HasOptionalGroups && Descriptor.MaxRepetitionLevel == 0
            && _columnLogicalTypeOverride != null && LogicalTypeFactory == ParquetSharpRust.LogicalTypeFactory.Default)
        {
            return _logicalType;
        }
        return Descriptor.GetSystemTypes(LogicalTypeFactory, _columnLogicalTypeOverride, useNesting: Descriptor.HasOptionalGroups).Item3;
    }

    private Type ResolvePhysicalSystemType()
    {
        if (LogicalTypeFactory == ParquetSharpRust.LogicalTypeFactory.Default && _columnLogicalTypeOverride != typeof(ByteArray)
            && _columnLogicalTypeOverride != typeof(ByteArray?) && _columnLogicalTypeOverride != typeof(FixedLenByteArray)
            && _columnLogicalTypeOverride != typeof(FixedLenByteArray?))
        {
            return typeof(byte[]);
        }
        try
        {
            return Descriptor.GetSystemTypes(LogicalTypeFactory, _columnLogicalTypeOverride, useNesting: false).physicalType;
        }
        catch
        {
            return typeof(byte[]);
        }
    }

    public LogicalColumnWriter<TElement> LogicalWriter<TElement>(int bufferLength = 4096)
    {
        ValidateWriter(bufferLength);
        var expected = Descriptor.GetSystemTypes(LogicalTypeFactory, _columnLogicalTypeOverride, useNesting: true).Item3;
        var flat = Descriptor.GetSystemTypes(LogicalTypeFactory, _columnLogicalTypeOverride, useNesting: false).Item3;
        if (Descriptor.HasOptionalGroups && typeof(TElement) != expected)
            throw new InvalidCastException($"Optional groups require the nested element type {expected}.");
        var isCompatibleDate = Descriptor.Logical == 7 && Descriptor.MaxRepetitionLevel == 0 && !Descriptor.HasOptionalGroups && (
            Descriptor.Nullable
                ? (typeof(TElement) == typeof(Date?) || typeof(TElement) == typeof(DateOnly?) || typeof(TElement) == typeof(DateTime?))
                : (typeof(TElement) == typeof(Date) || typeof(TElement) == typeof(DateOnly) || typeof(TElement) == typeof(DateTime)));
        if (!isCompatibleDate && typeof(TElement) != _logicalType && typeof(TElement) != expected && typeof(TElement) != flat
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
        if (_delegateSource != null)
        {
            _delegateSource.ValidateWriter(bufferLength);
            return;
        }
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnWriter));
        if (_closed) throw new InvalidOperationException("The column writer is closed.");
        if (bufferLength <= 0) throw new ArgumentOutOfRangeException(nameof(bufferLength));
    }

    internal void WriteBatch(ReadOnlySpan<byte> values, int physicalCount, ReadOnlySpan<short> levels,
        ReadOnlySpan<short> repetitions = default, CancellationToken cancellationToken = default)
    {
        if (_delegateSource != null)
        {
            _delegateSource.WriteBatch(values, physicalCount, levels, repetitions, cancellationToken);
            return;
        }
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnWriter));
        if (_closed) throw new InvalidOperationException("The column writer is closed.");
        _fileWriter.WriteBatch(_generation, ColumnIndex, values, physicalCount, levels, repetitions, cancellationToken);
        var rows = levels.IsEmpty ? physicalCount : levels.Length;
        if (!repetitions.IsEmpty)
        {
            rows = 0;
            foreach (var level in repetitions) if (level == 0) ++rows;
        }
        _rowWritten = checked(_rowWritten + rows);
    }

    public virtual long Close() => Close(CancellationToken.None);

    public long Close(CancellationToken cancellationToken)
    {
        if (_delegateSource != null) return _delegateSource.Close(cancellationToken);
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnWriter));
        if (_closed) return _closeResult;
        _closeResult = _fileWriter.CloseColumn(_generation, ColumnIndex, cancellationToken);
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
    private readonly Type? _columnLogicalTypeOverride;
    private readonly LogicalTypeFactory _logicalTypeFactory;
    private readonly LogicalWriteConverterFactory _logicalWriteConverterFactory;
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
