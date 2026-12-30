using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using ParquetSharpRust.Schema;
using ArrowSchema = Apache.Arrow.Schema;

namespace ParquetSharpRust.Arrow;

public sealed class FileWriter : IDisposable
{
    private sealed class CachedSchemaPlan
    {
        internal CachedSchemaPlan(
            ArrowColumn[] columns,
            int[] leafOffsets,
            Column[]? flatColumns,
            byte[][]? flatColumnNames,
            SchemaDescriptor? flatSchema,
            bool allColumnsSupportWriteCdi,
            IReadOnlyDictionary<string, string>? storedMetadata)
        {
            Columns = columns;
            LeafOffsets = leafOffsets;
            FlatColumns = flatColumns;
            FlatColumnNames = flatColumnNames;
            FlatSchema = flatSchema;
            AllColumnsSupportWriteCdi = allColumnsSupportWriteCdi;
            StoredMetadata = storedMetadata;
        }

        internal ArrowColumn[] Columns { get; }
        internal int[] LeafOffsets { get; }
        internal Column[]? FlatColumns { get; }
        internal byte[][]? FlatColumnNames { get; }
        internal SchemaDescriptor? FlatSchema { get; }
        internal bool AllColumnsSupportWriteCdi { get; }
        internal IReadOnlyDictionary<string, string>? StoredMetadata { get; }
    }

    private static readonly ConditionalWeakTable<ArrowSchema, CachedSchemaPlan> DefaultSchemaPlans = new();
    private static readonly ConditionalWeakTable<ArrowSchema, CachedSchemaPlan> StoredSchemaPlans = new();
    private static readonly ArrowWriterProperties DefaultStoredSchemaOptions = new(storeSchema: true);
    private static readonly WriterProperties DefaultWriterProperties = new WriterPropertiesBuilder().Build();

    public FileWriter(string path, ArrowSchema schema, WriterProperties? properties = null, ArrowWriterProperties? arrowProperties = null)
    {
        Schema = schema ?? throw new ArgumentNullException(nameof(schema));
        _options = arrowProperties ?? ArrowWriterProperties.GetDefault();
        var resolvedProperties = properties ?? DefaultWriterProperties;
        _pageChecksumEnabled = resolvedProperties.PageChecksumEnabled;
        InitializePlan(
            schema,
            _options,
            out _columns,
            out _leafOffsets,
            out var flatColumns,
            out var flatColumnNames,
            out var flatSchema,
            out _allColumnsSupportWriteCdi,
            out var metadata);
        _writer = flatColumns != null
            ? (flatSchema != null && flatColumnNames != null && !resolvedProperties.StoreDecimalAsInteger
                ? new ParquetFileWriter(flatSchema, path, flatColumns, flatColumnNames, resolvedProperties, metadata)
                : new ParquetFileWriter(path, flatColumns, resolvedProperties, metadata))
            : new ParquetFileWriter(path, CreateSchema(properties), resolvedProperties, metadata);
    }

    public FileWriter(Stream stream, ArrowSchema schema, WriterProperties? properties = null,
        ArrowWriterProperties? arrowProperties = null, bool leaveOpen = false)
    {
        Schema = schema ?? throw new ArgumentNullException(nameof(schema));
        _options = arrowProperties ?? ArrowWriterProperties.GetDefault();
        var resolvedProperties = properties ?? DefaultWriterProperties;
        _pageChecksumEnabled = resolvedProperties.PageChecksumEnabled;
        InitializePlan(
            schema,
            _options,
            out _columns,
            out _leafOffsets,
            out var flatColumns,
            out var flatColumnNames,
            out var flatSchema,
            out _allColumnsSupportWriteCdi,
            out var metadata);
        _writer = flatColumns != null
            ? (flatSchema != null && flatColumnNames != null && !resolvedProperties.StoreDecimalAsInteger
                ? new ParquetFileWriter(flatSchema, stream, flatColumns, flatColumnNames, resolvedProperties, metadata, leaveOpen)
                : new ParquetFileWriter(stream, flatColumns, null, resolvedProperties, metadata, leaveOpen))
            : new ParquetFileWriter(stream, CreateSchema(properties), resolvedProperties, metadata, leaveOpen);
    }

    private static void InitializePlan(
        ArrowSchema schema,
        ArrowWriterProperties options,
        out ArrowColumn[] columns,
        out int[] leafOffsets,
        out Column[]? flatColumns,
        out byte[][]? flatColumnNames,
        out SchemaDescriptor? flatSchema,
        out bool allColumnsSupportWriteCdi,
        out IReadOnlyDictionary<string, string>? metadata)
    {
        if (schema.Metadata == null
            && !options.CoerceTimestampsEnabled
            && options.CompliantNestedTypes)
        {
            var table = options.StoreSchema ? StoredSchemaPlans : DefaultSchemaPlans;
            var cached = table.GetValue(schema, s =>
            {
                var planOptions = options.StoreSchema ? DefaultStoredSchemaOptions : ArrowWriterProperties.GetDefault();
                var cols = CreateColumns(s, planOptions);
                var offsets = ComputeLeafOffsets(cols);
                var flat = TryGetFlatColumns(cols, out var f) ? f : null;
                var flatNames = flat != null ? System.Array.ConvertAll(flat, c => System.Text.Encoding.UTF8.GetBytes(c.Name)) : null;
                var cachedSchema = flat != null ? new SchemaDescriptor(flat, storeDecimalAsInteger: false) : null;
                var allCdi = ComputeAllColumnsSupportWriteCdi(cols);
                var meta = options.StoreSchema
                    ? new Dictionary<string, string>(1)
                    {
                        ["ARROW:schema"] = SerializeArrowSchemaBase64(s)
                    }
                    : null;
                return new CachedSchemaPlan(cols, offsets, flat, flatNames, cachedSchema, allCdi, meta);
            });
            columns = cached.Columns;
            leafOffsets = cached.LeafOffsets;
            flatColumns = cached.FlatColumns;
            flatColumnNames = cached.FlatColumnNames;
            flatSchema = cached.FlatSchema;
            allColumnsSupportWriteCdi = cached.AllColumnsSupportWriteCdi;
            metadata = cached.StoredMetadata;
            return;
        }

        columns = CreateColumns(schema, options);
        leafOffsets = ComputeLeafOffsets(columns);
        flatColumns = TryGetFlatColumns(columns, out var resolvedFlat) ? resolvedFlat : null;
        flatColumnNames = null;
        flatSchema = null;
        allColumnsSupportWriteCdi = ComputeAllColumnsSupportWriteCdi(columns);
        metadata = Metadata(schema, options);
    }

    private static bool ComputeAllColumnsSupportWriteCdi(ArrowColumn[] columns)
    {
        for (var i = 0; i < columns.Length; ++i)
        {
            if (!columns[i].SupportsWriteCdi) return false;
        }
        return true;
    }

    private static int[] ComputeLeafOffsets(ArrowColumn[] columns)
    {
        var offsets = new int[columns.Length];
        var cursor = 0;
        for (var i = 0; i < columns.Length; ++i)
        {
            offsets[i] = cursor;
            cursor += columns[i].LeafCount;
        }
        return offsets;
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

    private GroupNode CreateSchema(WriterProperties? properties)
    {
        var storeDecimalAsInteger = properties?.StoreDecimalAsInteger ?? false;
        var nodes = new Node[_columns.Length];
        for (var i = 0; i < _columns.Length; ++i)
            nodes[i] = _columns[i].CreateSchemaNode(storeDecimalAsInteger, _options);
        return new GroupNode("schema", Repetition.Required, nodes, LogicalType.None());
    }

    public void NewRowGroup() => NewRowGroup(long.MaxValue);

    public void NewRowGroup(long chunkSize) => NewRowGroup(chunkSize, CancellationToken.None);

    public void NewRowGroup(long chunkSize, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Check();
        if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        FinishGroup(cancellationToken);
        Mutate(() => _group = _writer.AppendBufferedRowGroup());
        _chunkSize = chunkSize;
        _leafIndex = 0;
    }

    public void NewBufferedRowGroup() => NewBufferedRowGroup(CancellationToken.None);

    public void NewBufferedRowGroup(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Check();
        FinishGroup(cancellationToken);
        _buffered = true;
    }

    public void WriteColumnChunk(IArrowArray array) => WriteColumnChunk(array, CancellationToken.None);

    public void WriteColumnChunk(IArrowArray array, CancellationToken cancellationToken)
    {
        if (array == null) throw new ArgumentNullException(nameof(array));
        WriteColumnChunk(new ChunkedArray(new[] { array }), cancellationToken);
    }

    public void WriteColumnChunk(ChunkedArray array) => WriteColumnChunk(array, CancellationToken.None);

    public void WriteColumnChunk(ChunkedArray array, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Check();
        if (array == null) throw new ArgumentNullException(nameof(array));
        if (_buffered || _group == null) throw new InvalidOperationException("Call NewRowGroup before writing column chunks.");
        if (_columnIndex == _columns.Length) throw new InvalidOperationException("All columns in the row group have been written.");
        if (array.Length > _chunkSize) throw new ArgumentException("Column exceeds the row group's chunk size.", nameof(array));
        if (_columnIndex > 0 && array.Length != _groupRows) throw new ArgumentException("Column row counts must match.", nameof(array));
        var adapter = _columns[_columnIndex];
        ValidateChunkedArray(adapter, array);
        try
        {
            WriteChunkedColumn(_group, _columnIndex, array, 0, array.Length, closeColumns: true, cancellationToken);
            _leafIndex += adapter.LeafCount;
            _groupRows = array.Length;
            ++_columnIndex;
        }
        catch (Exception exception)
        {
            Fault(exception);
            throw;
        }
    }

    public void WriteRecordBatch(RecordBatch recordBatch, long chunkSize = 1024 * 1024) =>
        WriteRecordBatch(recordBatch, chunkSize, CancellationToken.None);

    public void WriteRecordBatch(RecordBatch recordBatch, long chunkSize, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Check();
        ValidateBatch(recordBatch);
        if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        FinishGroup(cancellationToken);
        try
        {
            for (var offset = 0; offset < recordBatch.Length;)
            {
                var count = (int)Math.Min(chunkSize, recordBatch.Length - offset);
                if (!_pageChecksumEnabled && _allColumnsSupportWriteCdi)
                {
                    var generation = _writer.AppendBufferedRowGroupGeneration();
                    for (var index = 0; index < _columns.Length; ++index)
                    {
                        var adapter = _columns[index];
                        _writer.WriteArrowColumn(
                            generation,
                            _leafOffsets[index],
                            recordBatch.Column(index),
                            offset,
                            count,
                            adapter.CdiField,
                            adapter.CdiFormatBytes,
                            adapter.CdiNameBytes,
                            cancellationToken);
                    }
                    _writer.CloseRowGroup(generation, cancellationToken);
                }
                else
                {
                    using var group = _writer.AppendBufferedRowGroup();
                    for (var index = 0; index < _columns.Length; ++index)
                    {
                        WriteColumnSlice(group, index, recordBatch.Column(index), offset, count, closeColumns: true, cancellationToken);
                    }
                    group.Close(cancellationToken);
                }
                offset += count;
            }
        }
        catch (Exception exception)
        {
            Fault(exception);
            throw;
        }
    }

    public void WriteBufferedRecordBatch(RecordBatch recordBatch) => WriteBufferedRecordBatch(recordBatch, CancellationToken.None);

    public void WriteBufferedRecordBatch(RecordBatch recordBatch, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Check();
        if (!_buffered) throw new InvalidOperationException("Call NewBufferedRowGroup before writing buffered batches.");
        ValidateBatch(recordBatch);
        try
        {
            _bufferedGroup ??= _writer.AppendBufferedRowGroup();
            for (var index = 0; index < _columns.Length; ++index)
            {
                WriteColumnSlice(_bufferedGroup, index, recordBatch.Column(index), 0, recordBatch.Length, closeColumns: false, cancellationToken);
            }
        }
        catch (Exception exception)
        {
            Fault(exception);
            throw;
        }
    }

    public void WriteTable(Table table, long chunkSize = 1024 * 1024) =>
        WriteTable(table, chunkSize, CancellationToken.None);

    public void WriteTable(Table table, long chunkSize, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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
        FinishGroup(cancellationToken);
        try
        {
            for (long offset = 0; offset < table.RowCount;)
            {
                var count = Math.Min(chunkSize, table.RowCount - offset);
                using var group = _writer.AppendBufferedRowGroup();
                for (var index = 0; index < _columns.Length; ++index)
                {
                    WriteChunkedColumn(group, index, table.Column(index).Data, offset, count, closeColumns: true, cancellationToken);
                }
                group.Close(cancellationToken);
                offset += count;
            }
        }
        catch (Exception exception)
        {
            Fault(exception);
            throw;
        }
    }

    private void WriteColumnSlice(
        RowGroupWriter group,
        int index,
        IArrowArray array,
        int offset,
        int count,
        bool closeColumns,
        CancellationToken cancellationToken)
    {
        var adapter = _columns[index];
        var leafOffset = _leafOffsets[index];
        if (!_pageChecksumEnabled && adapter.SupportsWriteCdi)
        {
            group.WriteArrowColumn(
                leafOffset,
                array,
                offset,
                count,
                adapter.CdiField,
                adapter.CdiFormatBytes,
                adapter.CdiNameBytes,
                cancellationToken);
            return;
        }

        var leafCount = adapter.LeafCount;
        var writers = leafCount == 1 ? (_singleWriter ??= new ColumnWriter[1]) : new ColumnWriter[leafCount];
        try
        {
            for (var k = 0; k < writers.Length; ++k)
                writers[k] = group.Column(leafOffset + k);
            adapter.Write(writers, array, offset, count, cancellationToken);
            if (closeColumns)
            {
                for (var k = 0; k < writers.Length; ++k)
                    writers[k].Close(cancellationToken);
            }
        }
        finally
        {
            for (var k = 0; k < writers.Length; ++k)
            {
                if (closeColumns) writers[k]?.Dispose();
                writers[k] = null!;
            }
        }
    }

    private void WriteChunkedColumn(
        RowGroupWriter group,
        int index,
        ChunkedArray array,
        long offset,
        long length,
        bool closeColumns,
        CancellationToken cancellationToken)
    {
        var adapter = _columns[index];
        var leafOffset = _leafOffsets[index];
        if (!_pageChecksumEnabled && adapter.SupportsWriteCdi)
        {
            for (var chunk = 0; chunk < array.ArrayCount && length > 0; ++chunk)
            {
                var data = array.ArrowArray(chunk);
                if (offset >= data.Length) { offset -= data.Length; continue; }
                var count = (int)Math.Min(length, data.Length - offset);
                group.WriteArrowColumn(
                    leafOffset,
                    data,
                    (int)offset,
                    count,
                    adapter.CdiField,
                    adapter.CdiFormatBytes,
                    adapter.CdiNameBytes,
                    cancellationToken);
                length -= count;
                offset = 0;
            }
            if (length != 0) throw new ArgumentException("Chunked array ended before the requested row count.");
            return;
        }

        var leafCount = adapter.LeafCount;
        var writers = leafCount == 1 ? (_singleWriter ??= new ColumnWriter[1]) : new ColumnWriter[leafCount];
        try
        {
            for (var k = 0; k < writers.Length; ++k)
                writers[k] = group.Column(leafOffset + k);
            WriteRange(writers, adapter, array, offset, length, cancellationToken);
            if (closeColumns)
            {
                for (var k = 0; k < writers.Length; ++k)
                    writers[k].Close(cancellationToken);
            }
        }
        finally
        {
            for (var k = 0; k < writers.Length; ++k)
            {
                if (closeColumns) writers[k]?.Dispose();
                writers[k] = null!;
            }
        }
    }

    private static void WriteRange(
        ReadOnlySpan<ColumnWriter> writers,
        ArrowColumn adapter,
        ChunkedArray array,
        long offset,
        long length,
        CancellationToken cancellationToken)
    {
        for (var chunk = 0; chunk < array.ArrayCount && length > 0; ++chunk)
        {
            var data = array.ArrowArray(chunk);
            if (offset >= data.Length) { offset -= data.Length; continue; }
            var count = (int)Math.Min(length, data.Length - offset);
            adapter.Write(writers, data, (int)offset, count, cancellationToken);
            length -= count;
            offset = 0;
        }
        if (length != 0) throw new ArgumentException("Chunked array ended before the requested row count.");
    }

    public void Close() => Close(CancellationToken.None);

    public void Close(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed) throw new ObjectDisposedException(nameof(FileWriter));
        if (_closed) return;
        Check();
        FinishGroup(cancellationToken);
        try
        {
            _writer.Close(cancellationToken);
        }
        catch (Exception exception)
        {
            Fault(exception);
            throw;
        }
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
            array.ValidateBuffers();
            _columns[index].Validate(array, 0, batch.Length);
        }
    }

    private void ValidateSchema(ArrowSchema schema)
    {
        if (ReferenceEquals(schema, Schema)) return;
        if (schema.FieldsList.Count != Schema.FieldsList.Count) throw new ArgumentException("Schema field count does not match.");
        for (var index = 0; index < _columns.Length; ++index)
        {
            var expected = Schema.GetFieldByIndex(index);
            var actual = schema.GetFieldByIndex(index);
            if (actual.Name != expected.Name || actual.IsNullable != expected.IsNullable || !ArrowColumn.SameType(actual.DataType, expected.DataType))
                throw new ArgumentException($"Schema field {index} does not match the writer schema.");
        }
    }

    private void FinishGroup(CancellationToken cancellationToken)
    {
        if (_buffered)
        {
            if (_bufferedGroup != null)
            {
                CloseGroup(_bufferedGroup, cancellationToken);
                _bufferedGroup.Dispose();
                _bufferedGroup = null;
            }
            _buffered = false;
        }
        if (_group != null)
        {
            if (_columnIndex != _columns.Length) throw new InvalidOperationException("Write every column before closing the row group.");
            CloseGroup(_group, cancellationToken);
            _group.Dispose();
            _group = null;
            _columnIndex = 0;
            _leafIndex = 0;
        }
    }

    private void CloseGroup(RowGroupWriter group, CancellationToken cancellationToken)
    {
        try
        {
            group.Close(cancellationToken);
        }
        catch (Exception exception)
        {
            Fault(exception);
            throw;
        }
    }

    private static void ValidateChunkedArray(ArrowColumn adapter, ChunkedArray array)
    {
        for (var chunk = 0; chunk < array.ArrayCount; ++chunk)
        {
            var chunkArray = array.ArrowArray(chunk);
            chunkArray.ValidateBuffers();
            adapter.Validate(chunkArray, 0, chunkArray.Length);
        }
    }

    private void Mutate(Action action)
    {
        try { action(); }
        catch { _faulted = true; throw; }
    }

    private void Fault(Exception exception)
    {
        _faulted = true;
        if (exception is OperationCanceledException) _writer.Fault();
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
            metadata["ARROW:schema"] = SerializeArrowSchemaBase64(schema);
        }
        return metadata;
    }

    private static string SerializeArrowSchemaBase64(ArrowSchema schema)
    {
        using var buffer = new MemoryStream();
        using (var writer = new ArrowStreamWriter(buffer, schema, leaveOpen: true)) writer.WriteStart();
        if (buffer.TryGetBuffer(out var seg))
        {
            return Convert.ToBase64String(seg.AsSpan());
        }
        return Convert.ToBase64String(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    }

    private readonly ParquetFileWriter _writer;
    private readonly ArrowColumn[] _columns;
    private readonly int[] _leafOffsets;
    private readonly bool _pageChecksumEnabled;
    private readonly bool _allColumnsSupportWriteCdi;
    private readonly ArrowWriterProperties _options;
    private ColumnWriter[]? _singleWriter;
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
