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
        var options = arrowProperties ?? ArrowWriterProperties.GetDefault();
        _columns = CreateColumns(schema, options);
        _writer = new ParquetFileWriter(path, CreateSchema(properties),
            properties ?? new WriterPropertiesBuilder().Build(), Metadata(schema, options));
    }

    public FileWriter(Stream stream, ArrowSchema schema, WriterProperties? properties = null,
        ArrowWriterProperties? arrowProperties = null, bool leaveOpen = false)
    {
        Schema = schema ?? throw new ArgumentNullException(nameof(schema));
        var options = arrowProperties ?? ArrowWriterProperties.GetDefault();
        _columns = CreateColumns(schema, options);
        _writer = new ParquetFileWriter(stream, CreateSchema(properties),
            properties ?? new WriterPropertiesBuilder().Build(), Metadata(schema, options), leaveOpen);
    }

    public FileWriter(IO.OutputStream outputStream, ArrowSchema schema, WriterProperties? properties = null,
        ArrowWriterProperties? arrowProperties = null)
        : this((outputStream ?? throw new ArgumentNullException(nameof(outputStream))).Stream,
            schema, properties, arrowProperties, outputStream.LeaveOpen) { }

    public ArrowSchema Schema { get; }

    private GroupNode CreateSchema(WriterProperties? properties) => new GroupNode("schema", Repetition.Required,
        _columns.Select(column => column.CreateSchemaNode(properties?.StoreDecimalAsInteger ?? false)).ToArray(), LogicalType.None());

    public void NewRowGroup() => NewRowGroup(long.MaxValue);
    public void NewRowGroup(long chunkSize)
    {
        Check();
        if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        FinishGroup();
        Mutate(() => _group = _writer.AppendRowGroup());
        _chunkSize = chunkSize;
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
        for (var chunk = 0; chunk < array.ArrayCount; ++chunk)
            adapter.Validate(array.ArrowArray(chunk), 0, array.ArrowArray(chunk).Length);
        Mutate(() =>
        {
            using var column = _group.NextColumn();
            WriteRange(column, adapter, array, 0, array.Length);
            column.Close();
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
            Mutate(() =>
            {
                using var group = _writer.AppendRowGroup();
                for (var index = 0; index < _columns.Length; ++index)
                {
                    using var column = group.NextColumn();
                    _columns[index].Write(column, recordBatch.Column(index), start, count);
                    column.Close();
                }
                group.Close();
            });
            offset += count;
        }
    }

    public void WriteBufferedRecordBatch(RecordBatch recordBatch)
    {
        Check();
        if (!_buffered) throw new InvalidOperationException("Call NewBufferedRowGroup before writing buffered batches.");
        ValidateBatch(recordBatch);
        // Own the buffers: callers may dispose or reuse their batch before this group is flushed.
        _batches.Add(recordBatch.Clone());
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
            for (var chunk = 0; chunk < column.Data.ArrayCount; ++chunk)
            {
                var array = column.Data.ArrowArray(chunk);
                _columns[index].Validate(array, 0, array.Length);
            }
        }
        FinishGroup();
        for (long offset = 0; offset < table.RowCount;)
        {
            var count = Math.Min(chunkSize, table.RowCount - offset);
            var start = offset;
            Mutate(() =>
            {
                using var group = _writer.AppendRowGroup();
                for (var index = 0; index < _columns.Length; ++index)
                {
                    using var column = group.NextColumn();
                    WriteRange(column, _columns[index], table.Column(index).Data, start, count);
                    column.Close();
                }
                group.Close();
            });
            offset += count;
        }
    }

    private static void WriteRange(ColumnWriter writer, ArrowColumn adapter, ChunkedArray array, long offset, long length)
    {
        for (var chunk = 0; chunk < array.ArrayCount && length > 0; ++chunk)
        {
            var data = array.ArrowArray(chunk);
            if (offset >= data.Length) { offset -= data.Length; continue; }
            var count = (int)Math.Min(length, data.Length - offset);
            adapter.Write(writer, data, (int)offset, count);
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
            foreach (var batch in _batches) batch.Dispose();
            _batches.Clear();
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
            if (_batches.Count > 0)
                Mutate(() =>
                {
                    using var group = _writer.AppendRowGroup();
                    for (var index = 0; index < _columns.Length; ++index)
                    {
                        using var column = group.NextColumn();
                        foreach (var batch in _batches) _columns[index].Write(column, batch.Column(index), 0, batch.Length);
                        column.Close();
                    }
                    group.Close();
                });
            foreach (var batch in _batches) batch.Dispose();
            _batches.Clear();
            _buffered = false;
        }
        if (_group != null)
        {
            if (_columnIndex != _columns.Length) throw new InvalidOperationException("Write every column before closing the row group.");
            Mutate(_group.Close);
            _group.Dispose();
            _group = null;
            _columnIndex = 0;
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
        if (schema.FieldsList.Count == 0) throw new NotSupportedException("At least one flat Arrow column is required.");
        return schema.FieldsList.Select(field => ArrowColumn.Create(field, options)).ToArray();
    }

    private static IReadOnlyDictionary<string, string> Metadata(ArrowSchema schema, ArrowWriterProperties options)
    {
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
    private readonly List<RecordBatch> _batches = new List<RecordBatch>();
    private RowGroupWriter? _group;
    private int _columnIndex;
    private long _groupRows;
    private long _chunkSize = long.MaxValue;
    private bool _buffered;
    private bool _closed;
    private bool _faulted;
    private bool _disposed;
}
