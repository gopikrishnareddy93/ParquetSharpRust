using System;
using System.Threading;

namespace ParquetSharpRust;

public sealed class RowGroupWriter : IDisposable
{
    internal RowGroupWriter(ParquetFileWriter parquetFileWriter, ulong generation, bool buffered, int numColumns)
    {
        ParquetFileWriter = parquetFileWriter;
        _generation = generation;
        _buffered = buffered;
        _columns = new ColumnWriter?[numColumns];
    }

    public ParquetFileWriter ParquetFileWriter { get; }

    public bool Buffered => _buffered;

    public int CurrentColumn => ParquetFileWriter.GetCurrentColumn(_generation);

    public int NumColumns => ParquetFileWriter.GetNumColumns(_generation);

    public long NumRows => ParquetFileWriter.GetNumRows(_generation);

    public long TotalBytesWritten
    {
        get
        {
            if (_disposed) throw new ObjectDisposedException(nameof(RowGroupWriter));
            return ParquetFileWriter.GetRowGroupMetrics(_generation, _buffered).TotalBytesWritten;
        }
    }

    public long TotalCompressedBytes
    {
        get
        {
            if (_disposed) throw new ObjectDisposedException(nameof(RowGroupWriter));
            return ParquetFileWriter.GetRowGroupMetrics(_generation, _buffered).TotalCompressedBytes;
        }
    }

    public long InProgressRows
    {
        get
        {
            if (_disposed) throw new ObjectDisposedException(nameof(RowGroupWriter));
            return ParquetFileWriter.GetRowGroupLiveMetrics(_generation).InProgressRows;
        }
    }

    public long EstimatedInProgressBytes
    {
        get
        {
            if (_disposed) throw new ObjectDisposedException(nameof(RowGroupWriter));
            return ParquetFileWriter.GetRowGroupLiveMetrics(_generation).EstimatedInProgressBytes;
        }
    }

    public long EstimatedMemoryBytes
    {
        get
        {
            if (_disposed) throw new ObjectDisposedException(nameof(RowGroupWriter));
            return ParquetFileWriter.GetRowGroupLiveMetrics(_generation).EstimatedMemoryBytes;
        }
    }

    public ColumnWriter NextColumn()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(RowGroupWriter));
        if (_closed) throw new InvalidOperationException("The row group writer is closed.");
        if (_buffered)
            throw new ParquetException("NextColumn() is not supported on a buffered RowGroupWriter; use Column(i) instead.");
        var index = ParquetFileWriter.GetCurrentColumn(_generation) + 1;
        if ((uint)index >= (uint)_columns.Length)
            throw new InvalidOperationException("All columns have already been requested.");
        if (_columns[index] != null) return _columns[index]!;
        var column = ParquetFileWriter.NextColumn(_generation);
        _columns[index] = column;
        return column;
    }

    public ColumnWriter Column(int i)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(RowGroupWriter));
        if (_closed) throw new InvalidOperationException("The row group writer is closed.");
        if ((uint)i >= (uint)_columns.Length) throw new ArgumentOutOfRangeException(nameof(i));
        if (_columns[i] != null) return _columns[i]!;
        if (_buffered)
        {
            var bufferedColumn = ParquetFileWriter.OpenColumn(_generation, i);
            _columns[i] = bufferedColumn;
            return bufferedColumn;
        }
        if (i != ParquetFileWriter.GetCurrentColumn(_generation) + 1)
            throw new InvalidOperationException("Columns must be requested in schema order.");
        var column = ParquetFileWriter.NextColumn(_generation);
        _columns[i] = column;
        return column;
    }

    public void WriteVariant(VariantValue[] values)
    {
        if (values == null) throw new ArgumentNullException(nameof(values));
        WriteVariant(values.AsSpan());
    }

    public void WriteVariant(ReadOnlySpan<VariantValue> values)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(RowGroupWriter));
        if (_closed) throw new InvalidOperationException("The row group writer is closed.");
        ParquetFileWriter.WriteVariant(_generation, values);
    }

    public void WriteVariant(VariantValue?[] values)
    {
        if (values == null) throw new ArgumentNullException(nameof(values));
        WriteVariant(values.AsSpan());
    }

    public void WriteVariant(ReadOnlySpan<VariantValue?> values)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(RowGroupWriter));
        if (_closed) throw new InvalidOperationException("The row group writer is closed.");
        ParquetFileWriter.WriteVariant(_generation, values);
    }

    internal void WriteArrowColumn(
        int firstColumnIndex,
        Apache.Arrow.IArrowArray array,
        int offset,
        int length,
        Apache.Arrow.Field field,
        byte[]? cdiFormatBytes = null,
        byte[]? cdiNameBytes = null,
        CancellationToken cancellationToken = default)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(RowGroupWriter));
        if (_closed) throw new InvalidOperationException("The row group writer is closed.");
        ParquetFileWriter.WriteArrowColumn(
            _generation, firstColumnIndex, array, offset, length, field, cdiFormatBytes, cdiNameBytes, cancellationToken);
    }

    public void Close() => Close(CancellationToken.None);

    public void Close(CancellationToken cancellationToken)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(RowGroupWriter));
        if (_closed) return;
        ParquetFileWriter.CloseRowGroup(_generation, cancellationToken);
        _closed = true;
    }

    public void Dispose()
    {
        _disposed = true;
    }

    private readonly ulong _generation;
    private readonly bool _buffered;
    private readonly ColumnWriter?[] _columns;
    private bool _disposed;
    private bool _closed;
}
