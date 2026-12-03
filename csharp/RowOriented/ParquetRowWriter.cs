using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace ParquetSharpRust.RowOriented;

public sealed class ParquetRowWriter<TTuple> : IDisposable
{
    internal ParquetRowWriter(ParquetFileWriter writer, Func<TTuple, object?[]> getValues)
    {
        _writer = writer ?? throw new ArgumentNullException(nameof(writer));
        _members = TupleRowSchema.GetMembers(typeof(TTuple));
        TupleRowSchema.ValidateColumns(_members, writer.Schema);
        _getValues = getValues;
        _rows = new List<TTuple>();
    }

    internal static Func<TTuple, object?[]> CreateGetValues()
    {
        var row = Expression.Parameter(typeof(TTuple), "row");
        var expression = Expression.Lambda<Func<TTuple, object?[]>>(
            Expression.NewArrayInit(typeof(object),
                TupleRowSchema.GetMembers(typeof(TTuple)).Select(member =>
                    Expression.Convert(Expression.MakeMemberAccess(row, member), typeof(object)))), row);
        ParquetFile.OnWriteExpressionCreated?.Invoke(expression);
        return expression.Compile();
    }

    public SchemaDescriptor Schema
    {
        get
        {
            ThrowIfDisposed();
            return _writer.Schema;
        }
    }

    public WriterProperties WriterProperties
    {
        get
        {
            ThrowIfDisposed();
            return _writer.WriterProperties;
        }
    }

    public FileMetaData? FileMetaData
    {
        get
        {
            ThrowIfDisposed();
            if (_failed) throw new InvalidOperationException("The row writer has failed and cannot continue.");
            return _writer.FileMetaData;
        }
    }

    public IReadOnlyDictionary<string, string> KeyValueMetadata
    {
        get
        {
            ThrowIfDisposed();
            return _writer.KeyValueMetadata;
        }
    }

    public ColumnDescriptor ColumnDescriptor(int i)
    {
        ThrowIfDisposed();
        return _writer.ColumnDescriptor(i);
    }

    public long InProgressRows
    {
        get
        {
            ThrowIfDisposed();
            if (_failed) throw new InvalidOperationException("The row writer has failed and cannot continue.");
            return _writer.InProgressRows + _rows.Count;
        }
    }

    public long EstimatedInProgressBytes
    {
        get
        {
            ThrowIfDisposed();
            if (_failed) throw new InvalidOperationException("The row writer has failed and cannot continue.");
            return _writer.EstimatedInProgressBytes;
        }
    }

    public long EstimatedMemoryBytes
    {
        get
        {
            ThrowIfDisposed();
            if (_failed) throw new InvalidOperationException("The row writer has failed and cannot continue.");
            return _writer.EstimatedMemoryBytes;
        }
    }

    public WriterMetricsSnapshot GetMetricsSnapshot()
    {
        ThrowIfDisposed();
        if (_failed) throw new InvalidOperationException("The row writer has failed and cannot continue.");
        var snapshot = _writer.GetMetricsSnapshot();
        return _rows.Count == 0
            ? snapshot
            : snapshot with { TotalRowsWritten = snapshot.TotalRowsWritten + _rows.Count };
    }

    public void WriteRow(TTuple row)
    {
        WriteRowSpan(MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in row), 1));
    }

    public void WriteRows(IEnumerable<TTuple> rows)
    {
        ThrowIfUnavailable();
        if (rows == null) throw new ArgumentNullException(nameof(rows));
        var bufferedRows = new List<TTuple>();
        foreach (var row in rows)
        {
            if (row is null) throw new ArgumentException("Rows must not contain null.", nameof(rows));
            bufferedRows.Add(row);
        }
        _rows.AddRange(bufferedRows);
    }

    public void WriteRowSpan(ReadOnlySpan<TTuple> rows)
    {
        ThrowIfUnavailable();
        foreach (var row in rows)
            if (row is null) throw new ArgumentException("Rows must not contain null.", nameof(rows));
        foreach (var row in rows)
            _rows.Add(row);
    }

    public void StartNewRowGroup()
    {
        ThrowIfDisposed();
        if (_closed) throw new InvalidOperationException("The row writer is closed.");
        if (_failed) throw new InvalidOperationException("The row writer has failed and cannot continue.");
        FlushRows();
    }

    public void Close()
    {
        ThrowIfDisposed();
        if (_closed) return;
        if (_failed) throw new InvalidOperationException("The row writer has failed and cannot continue.");
        try
        {
            FlushRows();
            _writer.Close();
            _closed = true;
        }
        catch
        {
            _failed = true;
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (!_failed) FlushRows();
        }
        finally
        {
            _rows.Clear();
            _writer.Dispose();
        }
    }

    private void FlushRows()
    {
        if (_rows.Count == 0) return;
        try
        {
            using var rowGroup = _writer.AppendRowGroup();
            var rowValues = _rows.Select(_getValues).ToArray();
            for (var columnIndex = 0; columnIndex < _members.Length; ++columnIndex)
            {
                var values = Array.CreateInstance(TupleRowSchema.GetMemberType(_members[columnIndex]), _rows.Count);
                for (var rowIndex = 0; rowIndex < _rows.Count; ++rowIndex)
                    values.SetValue(rowValues[rowIndex][columnIndex], rowIndex);

                var logicalWriter = rowGroup.Column(columnIndex).LogicalWriter();
                try
                {
                    logicalWriter.GetType()
                        .GetMethod(nameof(LogicalColumnWriter<int>.WriteBatch), new[] { values.GetType() })!
                        .Invoke(logicalWriter, new object[] { values });
                }
                catch (TargetInvocationException exception) when (exception.InnerException != null)
                {
                    ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                    throw;
                }
            }
            rowGroup.Close();
            _rows.Clear();
        }
        catch
        {
            _failed = true;
            _rows.Clear();
            throw;
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ParquetRowWriter<TTuple>));
    }

    private void ThrowIfUnavailable()
    {
        ThrowIfDisposed();
        if (_closed) throw new InvalidOperationException("The row writer is closed.");
        if (_failed) throw new InvalidOperationException("The row writer has failed and cannot continue.");
    }

    private readonly ParquetFileWriter _writer;
    private readonly MemberInfo[] _members;
    private readonly Func<TTuple, object?[]> _getValues;
    private readonly List<TTuple> _rows;
    private bool _closed;
    private bool _failed;
    private bool _disposed;
}
