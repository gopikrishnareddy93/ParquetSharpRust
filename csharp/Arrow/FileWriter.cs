using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using ParquetSharpRust.Schema;
using ArrowSchema = Apache.Arrow.Schema;

namespace ParquetSharpRust.Arrow;

public sealed class FileWriter : IDisposable
{
    public FileWriter(string path, ArrowSchema schema, WriterProperties? properties = null, ArrowWriterProperties? arrowProperties = null)
    {
        Schema = schema ?? throw new ArgumentNullException(nameof(schema));
        _options = arrowProperties ?? ArrowWriterProperties.GetDefault();
        _columns = CreateColumns(schema, _options);
        var resolvedProperties = properties ?? new WriterPropertiesBuilder().Build();
        var metadata = Metadata(schema, _options);
        _writer = TryGetFlatColumns(_columns, out var flatColumns)
            ? new ParquetFileWriter(path, flatColumns, resolvedProperties, metadata)
            : new ParquetFileWriter(path, CreateSchema(properties), resolvedProperties, metadata);
    }

    public FileWriter(Stream stream, ArrowSchema schema, WriterProperties? properties = null,
        ArrowWriterProperties? arrowProperties = null, bool leaveOpen = false)
    {
        Schema = schema ?? throw new ArgumentNullException(nameof(schema));
        _options = arrowProperties ?? ArrowWriterProperties.GetDefault();
        _columns = CreateColumns(schema, _options);
        var resolvedProperties = properties ?? new WriterPropertiesBuilder().Build();
        var metadata = Metadata(schema, _options);
        _writer = TryGetFlatColumns(_columns, out var flatColumns)
            ? new ParquetFileWriter(stream, flatColumns, null, resolvedProperties, metadata, leaveOpen)
            : new ParquetFileWriter(stream, CreateSchema(properties), resolvedProperties, metadata, leaveOpen);
    }

    private static bool TryGetFlatColumns(ArrowColumn[] columns, out Column[] flatColumns)
    {
        for (var i = 0; i < columns.Length; ++i)
        {
            if (columns[i] is not ArrowColumn.LeafColumn leaf
                || (!leaf.Field.IsNullable && !leaf.Column.LogicalSystemType.IsValueType))
            {
                flatColumns = System.Array.Empty<Column>();
                return false;
            }
        }
        flatColumns = new Column[columns.Length];
        for (var i = 0; i < columns.Length; ++i)
            flatColumns[i] = ((ArrowColumn.LeafColumn)columns[i]).Column;
        return true;
    }

    public FileWriter(IO.OutputStream outputStream, ArrowSchema schema, WriterProperties? properties = null,
        ArrowWriterProperties? arrowProperties = null)
        : this((outputStream ?? throw new ArgumentNullException(nameof(outputStream))).Stream,
            schema, properties, arrowProperties, outputStream.LeaveOpen) { }

    public ArrowSchema Schema { get; }

    public long InProgressRows
    {
        get
        {
            if (_disposed) throw new ObjectDisposedException(nameof(FileWriter));
            if (_faulted) throw new InvalidOperationException("The Arrow writer is closed or faulted.");
            return _writer.InProgressRows;
        }
    }

    public long EstimatedInProgressBytes
    {
        get
        {
            if (_disposed) throw new ObjectDisposedException(nameof(FileWriter));
            if (_faulted) throw new InvalidOperationException("The Arrow writer is closed or faulted.");
            return _writer.EstimatedInProgressBytes;
        }
    }

    public long EstimatedMemoryBytes
    {
        get
        {
            if (_disposed) throw new ObjectDisposedException(nameof(FileWriter));
            if (_faulted) throw new InvalidOperationException("The Arrow writer is closed or faulted.");
            return _writer.EstimatedMemoryBytes;
        }
    }

    public WriterMetricsSnapshot GetMetricsSnapshot()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(FileWriter));
        if (_faulted) throw new InvalidOperationException("The Arrow writer is closed or faulted.");
        return _writer.GetMetricsSnapshot();
    }

    private GroupNode CreateSchema(WriterProperties? properties) => new GroupNode("schema", Repetition.Required,
        _columns.Select(column => column.CreateSchemaNode(properties?.StoreDecimalAsInteger ?? false, _options)).ToArray(), LogicalType.None());

    public void NewRowGroup() => NewRowGroup(long.MaxValue);
    public void NewRowGroup(long chunkSize)
    {
        Check();
        if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        FinishGroup();
        Mutate(() => _group = _writer.AppendBufferedRowGroup());
        _chunkSize = chunkSize;
        _leafIndex = 0;
    }

    public void NewBufferedRowGroup()
    {
        Check();
        FinishGroup();
        _buffered = true;
    }

    public void WriteColumnChunk(IArrowArray array)
    {
        if (array == null) throw new ArgumentNullException(nameof(array));
        WriteColumnChunk(new ChunkedArray(new[] { array }));
    }

    public void WriteColumnChunk(ChunkedArray array)
    {
        Check();
        if (array == null) throw new ArgumentNullException(nameof(array));
        if (_buffered || _group == null) throw new InvalidOperationException("Call NewRowGroup before writing column chunks.");
        if (_columnIndex == _columns.Length) throw new InvalidOperationException("All columns in the row group have been written.");
        if (array.Length > _chunkSize) throw new ArgumentException("Column exceeds the row group's chunk size.", nameof(array));
        if (_columnIndex > 0 && array.Length != _groupRows) throw new ArgumentException("Column row counts must match.", nameof(array));
        var adapter = _columns[_columnIndex];
        ValidateChunkedArray(adapter, array);
        Mutate(() =>
        {
            var writers = new ColumnWriter[adapter.LeafCount];
            try
            {
                for (var k = 0; k < writers.Length; ++k)
                    writers[k] = _group.Column(_leafIndex + k);
                WriteRange(writers, adapter, array, 0, array.Length);
                for (var k = 0; k < writers.Length; ++k)
                    writers[k].Close();
            }
            finally
            {
                for (var k = 0; k < writers.Length; ++k)
                    writers[k]?.Dispose();
            }
            _leafIndex += writers.Length;
            _groupRows = array.Length;
            ++_columnIndex;
        });
    }

    public void WriteRecordBatch(RecordBatch recordBatch, long chunkSize = 1024 * 1024)
    {
        Check();
        ValidateBatch(recordBatch);
        if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        FinishGroup();
        for (var offset = 0; offset < recordBatch.Length;)
        {
            var count = (int)Math.Min(chunkSize, recordBatch.Length - offset);
            var start = offset;
            WriteRowGroup((index, writers) => _columns[index].Write(writers, recordBatch.Column(index), start, count));
            offset += count;
        }
    }

    public void WriteBufferedRecordBatch(RecordBatch recordBatch)
    {
        Check();
        if (!_buffered) throw new InvalidOperationException("Call NewBufferedRowGroup before writing buffered batches.");
        ValidateBatch(recordBatch);
        Mutate(() =>
        {
            _bufferedGroup ??= _writer.AppendBufferedRowGroup();
            var leafOffset = 0;
            for (var index = 0; index < _columns.Length; ++index)
            {
                var leafCount = _columns[index].LeafCount;
                var writers = leafCount == 1 ? _singleWriter : new ColumnWriter[leafCount];
                try
                {
                    for (var k = 0; k < writers.Length; ++k)
                        writers[k] = _bufferedGroup.Column(leafOffset + k);
                    _columns[index].Write(writers, recordBatch.Column(index), 0, recordBatch.Length);
                }
                finally
                {
                    for (var k = 0; k < writers.Length; ++k)
                        writers[k] = null!;
                }
                leafOffset += leafCount;
            }
        });
    }

    public void WriteTable(Table table, long chunkSize = 1024 * 1024)
    {
        Check();
        if (table == null) throw new ArgumentNullException(nameof(table));
        if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        ValidateSchema(table.Schema);
        if (table.ColumnCount != _columns.Length) throw new ArgumentException("Table column count does not match the schema.", nameof(table));
        for (var index = 0; index < _columns.Length; ++index)
        {
            var column = table.Column(index);
            if (column.Length != table.RowCount) throw new ArgumentException("Table column row counts must match.", nameof(table));
            ValidateChunkedArray(_columns[index], column.Data);
        }
        FinishGroup();
        for (long offset = 0; offset < table.RowCount;)
        {
            var count = Math.Min(chunkSize, table.RowCount - offset);
            var start = offset;
            WriteRowGroup((index, writers) => WriteRange(writers, _columns[index], table.Column(index).Data, start, count));
            offset += count;
        }
    }

    private static void WriteRange(ReadOnlySpan<ColumnWriter> writers, ArrowColumn adapter, ChunkedArray array, long offset, long length)
    {
        for (var chunk = 0; chunk < array.ArrayCount && length > 0; ++chunk)
        {
            var data = array.ArrowArray(chunk);
            if (offset >= data.Length) { offset -= data.Length; continue; }
            var count = (int)Math.Min(length, data.Length - offset);
            adapter.Write(writers, data, (int)offset, count);
            length -= count;
            offset = 0;
        }
        if (length != 0) throw new ArgumentException("Chunked array ended before the requested row count.");
    }

    public void Close()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(FileWriter));
        if (_closed) return;
        Check();
        FinishGroup();
        Mutate(_writer.Close);
        _closed = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        try
        {
            if (!_closed && !_faulted) Close();
        }
        catch (Exception exception)
        {
            Trace.TraceError("ParquetSharpRust Arrow disposal could not complete the file: {0}", exception);
        }
        finally
        {
            _disposed = true;
            _bufferedGroup?.Dispose();
            _group?.Dispose();
            _writer.Dispose();
        }
    }

    private void ValidateBatch(RecordBatch batch)
    {
        if (batch == null) throw new ArgumentNullException(nameof(batch));
        ValidateSchema(batch.Schema);
        if (batch.ColumnCount != _columns.Length) throw new ArgumentException("Batch column count does not match the schema.", nameof(batch));
        for (var index = 0; index < _columns.Length; ++index)
        {
            var array = batch.Column(index);
            if (array.Length != batch.Length) throw new ArgumentException("Batch column lengths must match.", nameof(batch));
            _columns[index].Validate(array, 0, batch.Length);
        }
    }

    private void ValidateSchema(ArrowSchema schema)
    {
        if (schema.FieldsList.Count != Schema.FieldsList.Count) throw new ArgumentException("Schema field count does not match.");
        for (var index = 0; index < _columns.Length; ++index)
        {
            var expected = Schema.GetFieldByIndex(index);
            var actual = schema.GetFieldByIndex(index);
            if (actual.Name != expected.Name || actual.IsNullable != expected.IsNullable || !ArrowColumn.SameType(actual.DataType, expected.DataType))
                throw new ArgumentException($"Schema field {index} does not match the writer schema.");
        }
    }

    private void FinishGroup()
    {
        if (_buffered)
        {
            if (_bufferedGroup != null)
            {
                Mutate(() =>
                {
                    for (var i = 0; i < _bufferedGroup.NumColumns; ++i)
                    {
                        using var col = _bufferedGroup.Column(i);
                        col.Close();
                    }
                    _bufferedGroup.Close();
                });
                _bufferedGroup.Dispose();
                _bufferedGroup = null;
            }
            _buffered = false;
        }
        if (_group != null)
        {
            if (_columnIndex != _columns.Length) throw new InvalidOperationException("Write every column before closing the row group.");
            Mutate(_group.Close);
            _group.Dispose();
            _group = null;
            _columnIndex = 0;
            _leafIndex = 0;
        }
    }

    private void WriteRowGroup(Action<int, ColumnWriter[]> writeColumn) =>
        Mutate(() =>
        {
            using var group = _writer.AppendBufferedRowGroup();
            var leafOffset = 0;
            for (var index = 0; index < _columns.Length; ++index)
            {
                var leafCount = _columns[index].LeafCount;
                var writers = leafCount == 1 ? _singleWriter : new ColumnWriter[leafCount];
                try
                {
                    for (var k = 0; k < writers.Length; ++k)
                        writers[k] = group.Column(leafOffset + k);
                    writeColumn(index, writers);
                    for (var k = 0; k < writers.Length; ++k)
                        writers[k].Close();
                }
                finally
                {
                    for (var k = 0; k < writers.Length; ++k)
                    {
                        writers[k]?.Dispose();
                        writers[k] = null!;
                    }
                }
                leafOffset += writers.Length;
            }
            group.Close();
        });

    private static void ValidateChunkedArray(ArrowColumn adapter, ChunkedArray array)
    {
        for (var chunk = 0; chunk < array.ArrayCount; ++chunk)
        {
            var chunkArray = array.ArrowArray(chunk);
            adapter.Validate(chunkArray, 0, chunkArray.Length);
        }
    }

    private void Mutate(Action action)
    {
        try { action(); }
        catch { _faulted = true; throw; }
    }

    private void Check()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(FileWriter));
        if (_closed || _faulted) throw new InvalidOperationException("The Arrow writer is closed or faulted.");
    }

    private static ArrowColumn[] CreateColumns(ArrowSchema schema, ArrowWriterProperties options)
    {
        var fields = schema.FieldsList;
        if (fields.Count == 0) throw new NotSupportedException("At least one Arrow column is required.");
        var columns = new ArrowColumn[fields.Count];
        for (var i = 0; i < columns.Length; ++i)
            columns[i] = ArrowColumn.Create(fields[i], options);
        return columns;
    }

    private static IReadOnlyDictionary<string, string>? Metadata(ArrowSchema schema, ArrowWriterProperties options)
    {
        if (schema.Metadata == null && !options.StoreSchema)
            return null;
        var metadata = schema.Metadata == null ? new Dictionary<string, string>() : new Dictionary<string, string>(schema.Metadata);
        if (metadata.ContainsKey("ARROW:schema")) throw new ArgumentException("ARROW:schema is reserved for serialized Arrow schemas.", nameof(schema));
        if (options.StoreSchema)
        {
            using var buffer = new MemoryStream();
            using (var writer = new ArrowStreamWriter(buffer, schema, leaveOpen: true)) writer.WriteStart();
            metadata["ARROW:schema"] = Convert.ToBase64String(buffer.ToArray());
        }
        return metadata;
    }

    private readonly ParquetFileWriter _writer;
    private readonly ArrowColumn[] _columns;
    private readonly ColumnWriter[] _singleWriter = new ColumnWriter[1];
    private readonly ArrowWriterProperties _options;
    private RowGroupWriter? _bufferedGroup;
    private RowGroupWriter? _group;
    private int _columnIndex;
    private int _leafIndex;
    private long _groupRows;
    private long _chunkSize = long.MaxValue;
    private bool _buffered;
    private bool _closed;
    private bool _faulted;
    private bool _disposed;
}
