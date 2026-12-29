using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using TextEncoding = System.Text.Encoding;
using ParquetSharpRust.IO;
using ParquetSharpRust.Interop;
using ParquetSharpRust.Interop.Generated;
using ParquetSharpRust.Schema;

namespace ParquetSharpRust;

public sealed unsafe class ParquetFileWriter : IDisposable
{
    [InlineArray(8)]
    private struct DummyArrowBuffer8
    {
        private byte _element0;
    }

    [InlineArray(3)]
    private struct ArrowBufferPtrArray3
    {
        private IntPtr _element0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StackArrowArray
    {
        public long length;
        public long null_count;
        public long offset;
        public long n_buffers;
        public long n_children;
        public void* buffers;
        public void* children;
        public void* dictionary;
        public delegate* unmanaged[Cdecl]<StackArrowArray*, void> release;
        public void* private_data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StackArrowSchema
    {
        public byte* format;
        public byte* name;
        public byte* metadata;
        public long flags;
        public long n_children;
        public void* children;
        public void* dictionary;
        public delegate* unmanaged[Cdecl]<StackArrowSchema*, void> release;
        public void* private_data;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void NoOpReleaseArrowArray(StackArrowArray* cArray)
    {
        if (cArray != null) cArray->release = default;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void NoOpReleaseArrowSchema(StackArrowSchema* cSchema)
    {
        if (cSchema != null) cSchema->release = default;
    }

    public ParquetFileWriter(
        OutputStream outputStream, Column[] columns, Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(GetOutputStream(outputStream), columns, null, compression, keyValueMetadata, GetLeaveOpen(outputStream)) { }

    public ParquetFileWriter(
        OutputStream outputStream, ReadOnlySpan<Column> columns, Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(GetOutputStream(outputStream), columns.ToArray(), null, compression, keyValueMetadata, GetLeaveOpen(outputStream)) { }

    public ParquetFileWriter(
        OutputStream outputStream, Column[] columns, LogicalTypeFactory? logicalTypeFactory,
        Compression compression = Compression.Snappy, IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(GetOutputStream(outputStream), columns, logicalTypeFactory, compression, keyValueMetadata, GetLeaveOpen(outputStream)) { }

    public ParquetFileWriter(
        OutputStream outputStream, ReadOnlySpan<Column> columns, LogicalTypeFactory? logicalTypeFactory,
        Compression compression = Compression.Snappy, IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(GetOutputStream(outputStream), columns.ToArray(), logicalTypeFactory, compression, keyValueMetadata, GetLeaveOpen(outputStream)) { }

    public ParquetFileWriter(
        OutputStream outputStream, Column[] columns, LogicalTypeFactory? logicalTypeFactory,
        WriterProperties writerProperties, IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(GetOutputStream(outputStream), columns, logicalTypeFactory, writerProperties, keyValueMetadata, GetLeaveOpen(outputStream)) { }

    public ParquetFileWriter(
        OutputStream outputStream, ReadOnlySpan<Column> columns, LogicalTypeFactory? logicalTypeFactory,
        WriterProperties writerProperties, IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(GetOutputStream(outputStream), columns.ToArray(), logicalTypeFactory, writerProperties, keyValueMetadata, GetLeaveOpen(outputStream)) { }

    public ParquetFileWriter(
        OutputStream outputStream, Column[] columns, WriterProperties writerProperties,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(GetOutputStream(outputStream), columns, null, writerProperties, keyValueMetadata, GetLeaveOpen(outputStream)) { }

    public ParquetFileWriter(
        OutputStream outputStream, ReadOnlySpan<Column> columns, WriterProperties writerProperties,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(GetOutputStream(outputStream), columns.ToArray(), null, writerProperties, keyValueMetadata, GetLeaveOpen(outputStream)) { }

    public ParquetFileWriter(
        string path, Column[] columns, Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(path, columns, new WriterPropertiesBuilder().Compression(compression).Build(), keyValueMetadata) { }

    public ParquetFileWriter(
        string path, ReadOnlySpan<Column> columns, Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(path, columns.ToArray(), new WriterPropertiesBuilder().Compression(compression).Build(), keyValueMetadata) { }

    public ParquetFileWriter(string path, Column[] columns, LogicalTypeFactory? logicalTypeFactory,
        Compression compression = Compression.Snappy, IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(path, columns, logicalTypeFactory, new WriterPropertiesBuilder().Compression(compression).Build(), keyValueMetadata) { }

    public ParquetFileWriter(string path, ReadOnlySpan<Column> columns, LogicalTypeFactory? logicalTypeFactory,
        Compression compression = Compression.Snappy, IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(path, columns.ToArray(), logicalTypeFactory, new WriterPropertiesBuilder().Compression(compression).Build(), keyValueMetadata) { }

    public ParquetFileWriter(string path, Column[] columns, LogicalTypeFactory? logicalTypeFactory,
        WriterProperties writerProperties, IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(path, columns, (SchemaDescriptor?)null, writerProperties, keyValueMetadata, logicalTypeFactory) { }

    public ParquetFileWriter(string path, ReadOnlySpan<Column> columns, LogicalTypeFactory? logicalTypeFactory,
        WriterProperties writerProperties, IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(path, columns.ToArray(), (SchemaDescriptor?)null, writerProperties, keyValueMetadata, logicalTypeFactory) { }

    public ParquetFileWriter(
        string path, Column[] columns, WriterProperties writerProperties,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(path, columns, (SchemaDescriptor?)null, writerProperties, keyValueMetadata, null) { }

    public ParquetFileWriter(
        string path, ReadOnlySpan<Column> columns, WriterProperties writerProperties,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(path, columns.ToArray(), (SchemaDescriptor?)null, writerProperties, keyValueMetadata, null) { }

    public ParquetFileWriter(string path, GroupNode schema, WriterProperties writerProperties,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(path, new SchemaDescriptor(schema), writerProperties, keyValueMetadata) { }

    private ParquetFileWriter(string path, SchemaDescriptor schema, WriterProperties writerProperties,
        IReadOnlyDictionary<string, string>? keyValueMetadata)
        : this(path, schema.CreateColumns(), schema, writerProperties, keyValueMetadata, null) { }

    private ParquetFileWriter(string path, Column[] columns, SchemaDescriptor? schema,
        WriterProperties writerProperties, IReadOnlyDictionary<string, string>? keyValueMetadata,
        LogicalTypeFactory? logicalTypeFactory = null)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (writerProperties == null) throw new ArgumentNullException(nameof(writerProperties));
        _columns = Validate(columns, writerProperties.Codec, schema != null);
        _hasExplicitColumns = schema == null;
        LogicalTypeFactory = logicalTypeFactory ?? ParquetSharpRust.LogicalTypeFactory.Default;
        _schema = schema ?? (LogicalTypeFactory != ParquetSharpRust.LogicalTypeFactory.Default && !writerProperties.StoreDecimalAsInteger
            ? new SchemaDescriptor(Column.CreateSchemaNode(_columns, LogicalTypeFactory))
            : new SchemaDescriptor(_columns, writerProperties.StoreDecimalAsInteger));
        ValidateValueSchema(_schema, writerProperties);
        _writerProperties = writerProperties;
        _columnRows = new long[_columns.Length];
        NativeAbi.Verify();
        var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        _output = new NativeManagedOutputStream(stream, false);
        _metadata = keyValueMetadata;
        try
        {
            _handle = WriterHandle.Create(_columns, writerProperties, _output, _schema);
        }
        catch
        {
            try { if (stream.CanSeek) stream.SetLength(0); } catch { }
            stream.Dispose();
            throw;
        }
    }

    public ParquetFileWriter(
        Stream stream, Column[] columns, LogicalTypeFactory? logicalTypeFactory = null, Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null, bool leaveOpen = false)
        : this(stream, columns, logicalTypeFactory, new WriterPropertiesBuilder().Compression(compression).Build(), keyValueMetadata, leaveOpen) { }

    public ParquetFileWriter(
        Stream stream, ReadOnlySpan<Column> columns, LogicalTypeFactory? logicalTypeFactory = null, Compression compression = Compression.Snappy,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null, bool leaveOpen = false)
        : this(stream, columns.ToArray(), logicalTypeFactory, new WriterPropertiesBuilder().Compression(compression).Build(), keyValueMetadata, leaveOpen) { }

    public ParquetFileWriter(Stream stream, Column[] columns, LogicalTypeFactory? logicalTypeFactory,
        WriterProperties writerProperties, IReadOnlyDictionary<string, string>? keyValueMetadata = null, bool leaveOpen = false)
        : this(stream, columns, null, logicalTypeFactory, writerProperties, keyValueMetadata, leaveOpen) { }

    public ParquetFileWriter(Stream stream, ReadOnlySpan<Column> columns, LogicalTypeFactory? logicalTypeFactory,
        WriterProperties writerProperties, IReadOnlyDictionary<string, string>? keyValueMetadata = null, bool leaveOpen = false)
        : this(stream, columns.ToArray(), null, logicalTypeFactory, writerProperties, keyValueMetadata, leaveOpen) { }

    public ParquetFileWriter(Stream stream, GroupNode schema, WriterProperties writerProperties,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null, bool leaveOpen = false)
        : this(stream, new SchemaDescriptor(schema), writerProperties, keyValueMetadata, leaveOpen) { }

    public ParquetFileWriter(OutputStream outputStream, GroupNode schema, WriterProperties writerProperties,
        IReadOnlyDictionary<string, string>? keyValueMetadata = null)
        : this(GetOutputStream(outputStream), schema, writerProperties, keyValueMetadata, GetLeaveOpen(outputStream)) { }

    private ParquetFileWriter(Stream stream, SchemaDescriptor schema, WriterProperties writerProperties,
        IReadOnlyDictionary<string, string>? keyValueMetadata, bool leaveOpen)
        : this(stream, schema.CreateColumns(), schema, null, writerProperties, keyValueMetadata, leaveOpen) { }

    private ParquetFileWriter(Stream stream, Column[] columns, SchemaDescriptor? schema,
        LogicalTypeFactory? logicalTypeFactory, WriterProperties writerProperties,
        IReadOnlyDictionary<string, string>? keyValueMetadata, bool leaveOpen)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        if (!stream.CanWrite) throw new ArgumentException("The output stream must be writable.", nameof(stream));
        if (writerProperties == null) throw new ArgumentNullException(nameof(writerProperties));
        _columns = Validate(columns, writerProperties.Codec, schema != null);
        _hasExplicitColumns = schema == null;
        LogicalTypeFactory = logicalTypeFactory ?? ParquetSharpRust.LogicalTypeFactory.Default;
        _schema = schema ?? (LogicalTypeFactory != ParquetSharpRust.LogicalTypeFactory.Default && !writerProperties.StoreDecimalAsInteger
            ? new SchemaDescriptor(Column.CreateSchemaNode(_columns, LogicalTypeFactory))
            : new SchemaDescriptor(_columns, writerProperties.StoreDecimalAsInteger));
        ValidateValueSchema(_schema, writerProperties);
        _writerProperties = writerProperties;
        _columnRows = new long[_columns.Length];
        NativeAbi.Verify();
        _output = new NativeManagedOutputStream(stream, leaveOpen);
        _metadata = keyValueMetadata;
        // A failed constructor leaves caller-owned streams open.
        _handle = WriterHandle.Create(_columns, writerProperties, _output, _schema);
    }

    public SchemaDescriptor Schema
    {
        get
        {
            Enter(allowClosed: true);
            try { return _schema; }
            finally { Exit(); }
        }
    }

    private static void ValidateValueSchema(SchemaDescriptor schema, WriterProperties properties)
    {
        _ = schema;
        _ = properties;
    }

    internal ParquetFileWriter(
        SchemaDescriptor cachedSchema, string path, Column[] prevalidatedColumns, byte[][] prevalidatedNames,
        WriterProperties writerProperties, IReadOnlyDictionary<string, string>? keyValueMetadata)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (writerProperties == null) throw new ArgumentNullException(nameof(writerProperties));
        _columns = prevalidatedColumns;
        _hasExplicitColumns = true;
        LogicalTypeFactory = ParquetSharpRust.LogicalTypeFactory.Default;
        _schema = cachedSchema;
        _writerProperties = writerProperties;
        _columnRows = new long[_columns.Length];
        NativeAbi.Verify();
        var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        _output = new NativeManagedOutputStream(stream, false);
        _metadata = keyValueMetadata;
        try
        {
            _handle = WriterHandle.Create(_columns, prevalidatedNames, writerProperties, _output, _schema);
        }
        catch
        {
            try { if (stream.CanSeek) stream.SetLength(0); } catch { }
            stream.Dispose();
            throw;
        }
    }

    internal ParquetFileWriter(
        SchemaDescriptor cachedSchema, Stream stream, Column[] prevalidatedColumns, byte[][] prevalidatedNames,
        WriterProperties writerProperties, IReadOnlyDictionary<string, string>? keyValueMetadata, bool leaveOpen)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        if (!stream.CanWrite) throw new ArgumentException("The output stream must be writable.", nameof(stream));
        if (writerProperties == null) throw new ArgumentNullException(nameof(writerProperties));
        _columns = prevalidatedColumns;
        _hasExplicitColumns = true;
        LogicalTypeFactory = ParquetSharpRust.LogicalTypeFactory.Default;
        _schema = cachedSchema;
        _writerProperties = writerProperties;
        _columnRows = new long[_columns.Length];
        NativeAbi.Verify();
        _output = new NativeManagedOutputStream(stream, leaveOpen);
        _metadata = keyValueMetadata;
        _handle = WriterHandle.Create(_columns, prevalidatedNames, writerProperties, _output, _schema);
    }

    public ColumnDescriptor ColumnDescriptor(int i) => Schema.Column(i);

    public FileMetaData? FileMetaData
    {
        get
        {
            Enter(allowClosed: true);
            try
            {
                if (!_closed) return null;
                if (!_fileMetadata.HasValue)
                {
                    byte* result = null;
                    nuint resultLength = 0;
                    sbyte* error = null;
                    ++_ffiWriteCalls;
                    ParquetSharpRustTelemetry.RecordFfiCall();
                    var status = Methods.psr_writer_close_with_metadata(Pointer, &result, &resultLength, null, &error);
                    try
                    {
                        Check(status, error, "Read file metadata");
                        using var document = JsonDocument.Parse(new ReadOnlySpan<byte>(result, checked((int)resultLength)).ToArray());
                        _fileMetadata = document.RootElement.Clone();
                    }
                    finally
                    {
                        Methods.psr_reader_buffer_free(result, resultLength);
                    }
                }
                return new FileMetaData(_fileMetadata.Value, 0);
            }
            finally { Exit(); }
        }
    }

    public WriterProperties WriterProperties
    {
        get
        {
            Enter(allowClosed: true);
            try { return _writerProperties; }
            finally { Exit(); }
        }
    }

    public IReadOnlyDictionary<string, string> KeyValueMetadata => _metadata ?? EmptyMetadata;
    public LogicalTypeFactory LogicalTypeFactory { get; set; } = ParquetSharpRust.LogicalTypeFactory.Default;
    public LogicalWriteConverterFactory LogicalWriteConverterFactory { get; set; } =
        ParquetSharpRust.LogicalWriteConverterFactory.Default;

    public long InProgressRows
    {
        get
        {
            Enter(allowClosed: true);
            try { return QueryLiveMetricsCore().InProgressRows; }
            finally { Exit(); }
        }
    }

    public long EstimatedInProgressBytes
    {
        get
        {
            Enter(allowClosed: true);
            try { return QueryLiveMetricsCore().EstimatedInProgressBytes; }
            finally { Exit(); }
        }
    }

    public long EstimatedMemoryBytes
    {
        get
        {
            Enter(allowClosed: true);
            try { return QueryLiveMetricsCore().EstimatedMemoryBytes; }
            finally { Exit(); }
        }
    }

    public WriterMetricsSnapshot GetMetricsSnapshot()
    {
        Enter(allowClosed: true);
        try
        {
            var live = QueryLiveMetricsCore();
            return new WriterMetricsSnapshot(
                TotalRowsWritten: live.TotalRowsWritten,
                RowGroupsFlushed: live.RowGroupsFlushed,
                TotalUncompressedBytes: live.TotalUncompressedBytes,
                TotalCompressedBytes: live.TotalCompressedBytes,
                FfiWriteCalls: _ffiWriteCalls,
                ManagedStreamCallbacks: _output.CallbackCount,
                ManagedStreamBytesWritten: _output.BytesWritten,
                TotalFlushDuration: _totalFlushDuration,
                PeakEstimatedNativeMemoryBytes: live.PeakEstimatedMemoryBytes);
        }
        finally
        {
            Exit();
        }
    }

    public RowGroupWriter AppendRowGroup()
        => AppendRowGroup(buffered: false);

    public RowGroupWriter AppendBufferedRowGroup()
        => AppendRowGroup(buffered: true);

    private RowGroupWriter AppendRowGroup(bool buffered)
    {
        Enter();
        try
        {
            if (_rowGroupOpen)
            {
                FlushActiveRowGroup();
            }
            ulong generation = 0;
            sbyte* error = null;
            ++_ffiWriteCalls;
            ParquetSharpRustTelemetry.RecordFfiCall();
            var status = Methods.psr_writer_append_row_group(Pointer, &generation, &error);
            Check(status, error, "Append row group");
            _generation = generation;
            _columnIndex = -1;
            _bufferedRowGroup = buffered;
            Array.Clear(_columnRows, 0, _columnRows.Length);
            _currentRowGroupMaxRows = 0;
            _handle.ResetRowGroupBytes();
            _rowGroupOpen = true;
            return new RowGroupWriter(this, generation, buffered, _columns.Length);
        }
        finally
        {
            Exit();
        }
    }

    internal ColumnWriter NextColumn(ulong generation)
    {
        Enter();
        try
        {
            CheckGeneration(generation);
            if (!_rowGroupOpen) throw new InvalidOperationException("The row group writer is closed.");
            if (_columnIndex + 1 >= _columns.Length)
            {
                throw new InvalidOperationException("All columns have already been requested.");
            }
            uint index = 0;
            sbyte* error = null;
            ++_ffiWriteCalls;
            ParquetSharpRustTelemetry.RecordFfiCall();
            var status = Methods.psr_writer_next_column(Pointer, generation, &index, &error);
            Check(status, error, "Next column");
            _columnIndex = checked((int)index);
            return ColumnWriter.Create(this, generation, _columnIndex, _columns[_columnIndex],
                _schema.Column(_columnIndex), LogicalTypeFactory, LogicalWriteConverterFactory, _hasExplicitColumns);
        }
        finally
        {
            Exit();
        }
    }

    internal ColumnWriter OpenColumn(ulong generation, int index)
    {
        Enter();
        try
        {
            CheckGeneration(generation);
            if (!_rowGroupOpen) throw new InvalidOperationException("The row group writer is closed.");
            if ((uint)index >= (uint)_columns.Length) throw new ArgumentOutOfRangeException(nameof(index));
            sbyte* error = null;
            ++_ffiWriteCalls;
            ParquetSharpRustTelemetry.RecordFfiCall();
            var status = Methods.psr_writer_open_column(Pointer, generation, (uint)index, &error);
            Check(status, error, "Open column");
            _columnIndex = index;
            return ColumnWriter.Create(this, generation, index, _columns[index],
                _schema.Column(index), LogicalTypeFactory, LogicalWriteConverterFactory, _hasExplicitColumns);
        }
        finally
        {
            Exit();
        }
    }

    internal void WriteVariant(ulong generation, ReadOnlySpan<VariantValue> values) =>
        WriteVariant(generation, values, static (span, _) => VariantValue.PackBatch(span));

    internal void WriteVariant(ulong generation, ReadOnlySpan<VariantValue?> values) =>
        WriteVariant(generation, values, VariantValue.PackBatch);

    private void WriteVariant<T>(ulong generation, ReadOnlySpan<T> values, VariantBatchPacker<T> packBatch)
    {
        Enter();
        try
        {
            CheckGeneration(generation);
            if (!_rowGroupOpen) throw new InvalidOperationException("The row group writer is closed.");
            var firstColumnIndex = _columnIndex + 1;
            if ((uint)firstColumnIndex >= (uint)_columns.Length)
                throw new InvalidOperationException("All columns have already been requested.");
            var (_, allowNulls) = FindVariantGroupStartingAt(firstColumnIndex);
            var packed = packBatch(values, allowNulls);
            WriteVariantCore(generation, firstColumnIndex, packed, values.Length);
        }
        finally
        {
            Exit();
        }
    }

    private delegate byte[] VariantBatchPacker<T>(ReadOnlySpan<T> values, bool allowNulls);

    private (GroupNode Group, bool AllowNulls) FindVariantGroupStartingAt(int firstColumnIndex)
    {
        GroupNode? variantGroup = null;
        for (Node? node = _schema.Column(firstColumnIndex).SchemaNode; node != null; node = node.Parent)
        {
            if (node is GroupNode group && group.LogicalType is VariantLogicalType)
            {
                variantGroup = group;
                break;
            }
        }
        if (variantGroup == null)
            throw new InvalidOperationException($"Column {firstColumnIndex} is not the start of a Variant group.");
        if (firstColumnIndex > 0)
        {
            for (Node? prev = _schema.Column(firstColumnIndex - 1).SchemaNode; prev != null; prev = prev.Parent)
            {
                if (ReferenceEquals(prev, variantGroup))
                    throw new InvalidOperationException($"Column {firstColumnIndex} is inside Variant group '{variantGroup.Name}', not at its first column.");
            }
        }
        var allowNulls = false;
        for (Node? ancestor = variantGroup; ancestor?.Parent != null; ancestor = ancestor.Parent)
        {
            if (ancestor.Repetition == Repetition.Optional)
            {
                allowNulls = true;
                break;
            }
        }
        return (variantGroup, allowNulls);
    }

    private void WriteVariantCore(ulong generation, int firstColumnIndex, byte[] packed, int rowCount)
    {
        fixed (byte* packedPtr = packed)
        {
            uint columnsWritten = 0;
            sbyte* error = null;
            ++_ffiWriteCalls;
            ParquetSharpRustTelemetry.RecordFfiCall();
            var status = Methods.psr_writer_write_variant(
                Pointer, generation, packedPtr, (nuint)packed.Length, &columnsWritten, &error);
            Check(status, error, "Write variant");
            _handle.RecordRowGroupBytes(packed.Length);
            var count = checked((int)columnsWritten);
            for (var i = 0; i < count; ++i)
            {
                var colIdx = firstColumnIndex + i;
                _columnRows[colIdx] = checked(_columnRows[colIdx] + rowCount);
                if (_columnRows[colIdx] > _currentRowGroupMaxRows)
                {
                    var deltaRows = _columnRows[colIdx] - _currentRowGroupMaxRows;
                    _currentRowGroupMaxRows = _columnRows[colIdx];
                    ParquetSharpRustTelemetry.RecordWriterRows(deltaRows);
                }
            }
            _columnIndex = firstColumnIndex + count - 1;
        }
    }

    internal ulong AppendBufferedRowGroupGeneration()
    {
        Enter();
        try
        {
            if (_rowGroupOpen)
            {
                FlushActiveRowGroup();
            }
            ulong generation = 0;
            sbyte* error = null;
            ++_ffiWriteCalls;
            ParquetSharpRustTelemetry.RecordFfiCall();
            var status = Methods.psr_writer_append_row_group(Pointer, &generation, &error);
            Check(status, error, "Append row group");
            _generation = generation;
            _columnIndex = -1;
            _bufferedRowGroup = true;
            Array.Clear(_columnRows, 0, _columnRows.Length);
            _currentRowGroupMaxRows = 0;
            _rowGroupOpen = true;
            return generation;
        }
        finally
        {
            Exit();
        }
    }

    internal void WriteArrowColumn(
        ulong generation,
        int firstColumnIndex,
        Apache.Arrow.IArrowArray array,
        int offset,
        int length,
        Apache.Arrow.Field field,
        byte[]? cdiFormatBytes = null,
        byte[]? cdiNameBytes = null,
        CancellationToken cancellationToken = default)
    {
        byte flag = 0;
        using var cancellation = new NativeCancellation(cancellationToken, &flag);
        Enter();
        try
        {
            CheckGeneration(generation);
            if (!_rowGroupOpen) throw new InvalidOperationException("The row group writer is closed.");
            if ((uint)firstColumnIndex >= (uint)_columns.Length)
                throw new ArgumentOutOfRangeException(nameof(firstColumnIndex));
            if (!_bufferedRowGroup && firstColumnIndex != _columnIndex + 1 && firstColumnIndex != _columnIndex)
                throw new InvalidOperationException("Columns must be requested in schema order.");

            var data = array.Data;
            var buffers = data.Buffers;
            if (cdiFormatBytes != null
                && cdiNameBytes != null
                && (data.Children == null || data.Children.Length == 0)
                && data.Dictionary == null
                && (buffers.Length == 2 || buffers.Length == 3))
            {
                int sliceNullCount;
                if (offset == 0 && length == array.Length)
                {
                    sliceNullCount = array.NullCount;
                }
                else if (array.NullCount == 0 || buffers[0].IsEmpty)
                {
                    sliceNullCount = 0;
                }
                else
                {
                    sliceNullCount = length - Apache.Arrow.BitUtility.CountBits(buffers[0].Span, data.Offset + offset, length);
                }

                var hasNulls = sliceNullCount > 0 && !buffers[0].IsEmpty;
                DummyArrowBuffer8 dummyBuffer = default;
                ArrowBufferPtrArray3 bufPtrsBuffer = default;
                Span<byte> dummy = dummyBuffer;
                Span<IntPtr> bufPtrsSpan = bufPtrsBuffer;
                fixed (byte* formatPtr = cdiFormatBytes)
                fixed (byte* namePtr = cdiNameBytes)
                fixed (byte* b0 = hasNulls ? buffers[0].Span : default)
                fixed (byte* b1 = buffers[1].Span)
                fixed (byte* b2 = buffers.Length == 3 ? buffers[2].Span : default)
                {
                    var dummyPtr = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(dummy));
                    var bufPtrs = (byte**)Unsafe.AsPointer(ref MemoryMarshal.GetReference(bufPtrsSpan));
                    bufPtrs[0] = hasNulls ? b0 : null;
                    bufPtrs[1] = b1 != null ? b1 : dummyPtr;
                    bufPtrs[2] = b2 != null ? b2 : dummyPtr;

                    StackArrowArray stackArray = new()
                    {
                        length = length,
                        null_count = sliceNullCount,
                        offset = data.Offset + offset,
                        n_buffers = buffers.Length,
                        n_children = 0,
                        buffers = bufPtrs,
                        children = null,
                        dictionary = null,
                        release = &NoOpReleaseArrowArray,
                        private_data = null
                    };
                    StackArrowSchema stackSchema = new()
                    {
                        format = formatPtr,
                        name = namePtr,
                        metadata = null,
                        flags = field.IsNullable ? Apache.Arrow.C.CArrowSchema.ArrowFlagNullable : 0,
                        n_children = 0,
                        children = null,
                        dictionary = null,
                        release = &NoOpReleaseArrowSchema,
                        private_data = null
                    };

                    uint leafCount = 0;
                    ulong bytesWritten = 0;
                    sbyte* error = null;
                    ++_ffiWriteCalls;
                    ParquetSharpRustTelemetry.RecordFfiCall();
                    var status = Methods.psr_writer_write_arrow_column(
                        Pointer,
                        generation,
                        (uint)firstColumnIndex,
                        &stackArray,
                        &stackSchema,
                        &leafCount,
                        &bytesWritten,
                        cancellation.Flag,
                        &error);
                    Check(status, error, "Write Arrow column", cancellationToken);
                    var count = checked((int)leafCount);
                    for (var i = 0; i < count; ++i)
                    {
                        var colIdx = firstColumnIndex + i;
                        _columnRows[colIdx] = checked(_columnRows[colIdx] + length);
                        if (_columnRows[colIdx] > _currentRowGroupMaxRows)
                        {
                            var deltaRows = _columnRows[colIdx] - _currentRowGroupMaxRows;
                            _currentRowGroupMaxRows = _columnRows[colIdx];
                            ParquetSharpRustTelemetry.RecordWriterRows(deltaRows);
                        }
                    }
                    if (!_bufferedRowGroup)
                    {
                        _columnIndex = firstColumnIndex + count - 1;
                    }
                    return;
                }
            }

            if (offset != 0 || length != array.Length)
            {
                array = Apache.Arrow.ArrowArrayFactory.Slice(array, offset, length);
            }

            Apache.Arrow.C.CArrowArray cArray = default;
            Apache.Arrow.C.CArrowSchema cSchema = default;
            try
            {
                Apache.Arrow.C.CArrowSchemaExporter.ExportField(field, &cSchema);
                Apache.Arrow.C.CArrowArrayExporter.ExportArray(array, &cArray);
                uint leafCount = 0;
                ulong bytesWritten = 0;
                sbyte* error = null;
                ++_ffiWriteCalls;
                ParquetSharpRustTelemetry.RecordFfiCall();
                var status = Methods.psr_writer_write_arrow_column(
                    Pointer,
                    generation,
                    (uint)firstColumnIndex,
                    &cArray,
                    &cSchema,
                    &leafCount,
                    &bytesWritten,
                    cancellation.Flag,
                    &error);
                Check(status, error, "Write Arrow column", cancellationToken);
                var count = checked((int)leafCount);
                var rowCount = array.Length;
                for (var i = 0; i < count; ++i)
                {
                    var colIdx = firstColumnIndex + i;
                    _columnRows[colIdx] = checked(_columnRows[colIdx] + rowCount);
                    if (_columnRows[colIdx] > _currentRowGroupMaxRows)
                    {
                        var deltaRows = _columnRows[colIdx] - _currentRowGroupMaxRows;
                        _currentRowGroupMaxRows = _columnRows[colIdx];
                        ParquetSharpRustTelemetry.RecordWriterRows(deltaRows);
                    }
                }
                if (!_bufferedRowGroup)
                {
                    _columnIndex = firstColumnIndex + count - 1;
                }
            }
            finally
            {
                Methods.psr_arrow_release(&cArray, &cSchema);
            }
        }
        finally
        {
            Exit();
        }
    }

    internal long CloseColumn(ulong generation, int index, CancellationToken cancellationToken = default)
    {
        byte flag = 0;
        using var cancellation = new NativeCancellation(cancellationToken, &flag);
        Enter();
        try
        {
            CheckGeneration(generation);
            ulong bytesWritten = 0;
            sbyte* error = null;
            ++_ffiWriteCalls;
            ParquetSharpRustTelemetry.RecordFfiCall();
            var status = Methods.psr_writer_close_column(Pointer, generation, (uint)index, &bytesWritten, cancellation.Flag, &error);
            Check(status, error, "Close column", cancellationToken);
            try
            {
                return checked((long)bytesWritten);
            }
            catch
            {
                _faulted = true;
                throw;
            }
        }
        finally
        {
            Exit();
        }
    }

    internal void CloseRowGroup(ulong generation, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Enter();
        try
        {
            CheckGeneration(generation);
            if (!_rowGroupOpen) return;
            FlushActiveRowGroup(cancellationToken);
        }
        finally
        {
            Exit();
        }
    }

    private void FlushActiveRowGroup(CancellationToken cancellationToken = default)
    {
        byte flag = 0;
        using var cancellation = new NativeCancellation(cancellationToken, &flag);
        var startTimestamp = Stopwatch.GetTimestamp();
        sbyte* error = null;
        ++_ffiWriteCalls;
        ParquetSharpRustTelemetry.RecordFfiCall();
        var status = Methods.psr_writer_close_row_group(Pointer, _generation, cancellation.Flag, &error);
        Check(status, error, "Close row group", cancellationToken);
        var elapsed = Stopwatch.GetElapsedTime(startTimestamp);
        _totalFlushDuration += elapsed;
        _rowGroupOpen = false;
        _currentRowGroupMaxRows = 0;
        _handle.ResetRowGroupBytes();
        var live = QueryLiveMetricsCore();
        var deltaUncompressed = Math.Max(0L, live.TotalUncompressedBytes - _lastFlushedUncompressedBytes);
        var deltaCompressed = Math.Max(0L, live.TotalCompressedBytes - _lastFlushedCompressedBytes);
        _lastFlushedUncompressedBytes = live.TotalUncompressedBytes;
        _lastFlushedCompressedBytes = live.TotalCompressedBytes;
        ParquetSharpRustTelemetry.RecordWriterRowGroupFlush(
            deltaUncompressed,
            deltaCompressed,
            elapsed.TotalMilliseconds);
    }

    internal int GetCurrentColumn(ulong generation)
    {
        Enter();
        try
        {
            CheckGeneration(generation);
            return _columnIndex;
        }
        finally
        {
            Exit();
        }
    }

    internal int GetNumColumns(ulong generation)
    {
        Enter();
        try
        {
            CheckGeneration(generation);
            return _columns.Length;
        }
        finally
        {
            Exit();
        }
    }

    internal long GetNumRows(ulong generation)
    {
        Enter();
        try
        {
            CheckGeneration(generation);
            if (_bufferedRowGroup)
            {
                var bufferedRows = _columnRows[0];
                for (var index = 1; index < _columns.Length; ++index)
                {
                    if (_columnRows[index] != bufferedRows)
                    {
                        throw new InvalidOperationException("Column row counts do not match.");
                    }
                }
                return bufferedRows;
            }
            if (_columnIndex < 0) return 0;
            var rows = _columnRows[_columnIndex];
            for (var index = 0; index < _columnIndex; ++index)
            {
                if (_columnRows[index] != rows)
                {
                    throw new InvalidOperationException("Column row counts do not match.");
                }
            }
            return rows;
        }
        finally
        {
            Exit();
        }
    }

    internal bool IsBuffered(ulong generation)
    {
        Enter();
        try
        {
            CheckGeneration(generation);
            return _bufferedRowGroup;
        }
        finally
        {
            Exit();
        }
    }

    internal (long TotalBytesWritten, long TotalCompressedBytes) GetRowGroupMetrics(ulong generation, bool buffered)
    {
        Enter();
        try
        {
            CheckGeneration(generation);
            ulong bytesWritten = 0;
            ulong compressedBytes = 0;
            sbyte* error = null;
            ++_ffiWriteCalls;
            ParquetSharpRustTelemetry.RecordFfiCall();
            var status = Methods.psr_writer_row_group_metrics(
                Pointer, generation, buffered ? (byte)1 : (byte)0, &bytesWritten, &compressedBytes, &error);
            Check(status, error, "Row group metrics");
            return (checked((long)bytesWritten), checked((long)compressedBytes));
        }
        finally
        {
            Exit();
        }
    }

    internal (long InProgressRows, long EstimatedInProgressBytes, long EstimatedMemoryBytes) GetRowGroupLiveMetrics(ulong generation)
    {
        Enter(allowClosed: true);
        try
        {
            ulong rows = 0;
            ulong inProgressBytes = 0;
            ulong memoryBytes = 0;
            sbyte* error = null;
            ++_ffiWriteCalls;
            ParquetSharpRustTelemetry.RecordFfiCall();
            var status = Methods.psr_writer_row_group_live_metrics(
                Pointer, generation, &rows, &inProgressBytes, &memoryBytes, &error);
            Check(status, error, "Row group live metrics");
            return (checked((long)rows), checked((long)inProgressBytes), checked((long)memoryBytes));
        }
        finally
        {
            Exit();
        }
    }

    private (
        long InProgressRows,
        long EstimatedInProgressBytes,
        long EstimatedMemoryBytes,
        long TotalRowsWritten,
        int RowGroupsFlushed,
        long TotalUncompressedBytes,
        long TotalCompressedBytes,
        long PeakEstimatedMemoryBytes) QueryLiveMetricsCore()
    {
        ulong inProgressRows = 0;
        ulong estimatedInProgressBytes = 0;
        ulong estimatedMemoryBytes = 0;
        ulong totalRowsWritten = 0;
        ulong rowGroupsFlushed = 0;
        ulong totalUncompressedBytes = 0;
        ulong totalCompressedBytes = 0;
        ulong peakEstimatedMemoryBytes = 0;
        sbyte* error = null;
        var status = Methods.psr_writer_live_metrics(
            Pointer,
            &inProgressRows,
            &estimatedInProgressBytes,
            &estimatedMemoryBytes,
            &totalRowsWritten,
            &rowGroupsFlushed,
            &totalUncompressedBytes,
            &totalCompressedBytes,
            &peakEstimatedMemoryBytes,
            &error);
        Check(status, error, "Writer live metrics");
        return (
            checked((long)inProgressRows),
            checked((long)estimatedInProgressBytes),
            checked((long)estimatedMemoryBytes),
            checked((long)totalRowsWritten),
            checked((int)rowGroupsFlushed),
            checked((long)totalUncompressedBytes),
            checked((long)totalCompressedBytes),
            checked((long)peakEstimatedMemoryBytes));
    }

    internal void BeginWrite(ulong generation, int index)
    {
        Enter();
        try
        {
            CheckGeneration(generation);
            if (!_rowGroupOpen) throw new InvalidOperationException("The row group writer is closed.");
            if (!_bufferedRowGroup && index != _columnIndex)
            {
                throw new InvalidOperationException("The column writer is stale.");
            }
            _columnIndex = index;
        }
        catch
        {
            Exit();
            throw;
        }
    }

    internal void EndWrite() => Exit();

    internal void Fault() { _faulted = true; }

    internal void WriteBatch(ulong generation, int index, ReadOnlySpan<byte> values, int physicalCount,
        ReadOnlySpan<short> levels, ReadOnlySpan<short> repetitions = default, CancellationToken cancellationToken = default)
    {
        byte flag = 0;
        using var cancellation = new NativeCancellation(cancellationToken, &flag);
        fixed (byte* valuePointer = values)
        fixed (short* levelPointer = levels)
        fixed (short* repetitionPointer = repetitions)
        {
            sbyte* error = null;
            ++_ffiWriteCalls;
            ParquetSharpRustTelemetry.RecordFfiCall();
            var status = repetitions.IsEmpty ? Methods.psr_writer_write_batch(
                Pointer, generation, (uint)index, valuePointer, (nuint)values.Length, (nuint)physicalCount,
                levelPointer, (nuint)levels.Length, cancellation.Flag, &error)
                : Methods.psr_writer_write_batch_levels(
                    Pointer, generation, (uint)index, valuePointer, (nuint)values.Length, (nuint)physicalCount,
                    levelPointer, repetitionPointer, (nuint)levels.Length, cancellation.Flag, &error);
            Check(status, error, "Write batch", cancellationToken);
            var stagedBytes = (long)values.Length + ((long)levels.Length + repetitions.Length) * sizeof(short);
            _handle.RecordRowGroupBytes(stagedBytes);
            var rows = levels.IsEmpty ? physicalCount : levels.Length;
            if (!repetitions.IsEmpty)
            {
                rows = 0;
                foreach (var level in repetitions) if (level == 0) ++rows;
            }
            _columnRows[index] = checked(_columnRows[index] + rows);
            if (_columnRows[index] > _currentRowGroupMaxRows)
            {
                var deltaRows = _columnRows[index] - _currentRowGroupMaxRows;
                _currentRowGroupMaxRows = _columnRows[index];
                ParquetSharpRustTelemetry.RecordWriterRows(deltaRows);
            }
        }
    }

    public void Close() => Close(CancellationToken.None);

    public void Close(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Enter(allowClosed: true);
        try
        {
            if (_closed) return;
            CloseCore(cancellationToken);
        }
        finally
        {
            Exit();
        }
    }

    private void CloseCore(CancellationToken cancellationToken = default)
    {
        try
        {
            if (_rowGroupOpen)
            {
                FlushActiveRowGroup(cancellationToken);
            }
            if (_metadata != null)
            {
                foreach (var entry in _metadata)
                {
                    var key = Utf8.GetBytes(entry.Key);
                    var value = Utf8.GetBytes(entry.Value);
                    fixed (byte* keyPointer = key)
                    fixed (byte* valuePointer = value)
                    {
                        sbyte* metadataError = null;
                        ++_ffiWriteCalls;
                        ParquetSharpRustTelemetry.RecordFfiCall();
                        var metadataStatus = Methods.psr_writer_metadata(
                            Pointer, keyPointer, (nuint)key.Length, valuePointer, (nuint)value.Length, &metadataError);
                        Check(metadataStatus, metadataError, "Set file metadata");
                    }
                }
            }
            sbyte* error = null;
            byte flag = 0;
            using var cancellation = new NativeCancellation(cancellationToken, &flag);
            ++_ffiWriteCalls;
            ParquetSharpRustTelemetry.RecordFfiCall();
            var status = Methods.psr_writer_close(Pointer, cancellation.Flag, &error);
            Check(status, error, "Close file", cancellationToken);
            _handle.ReleaseMemoryPressure();
            _output.Flush();
            _output.Dispose();
            _closed = true;
            _rowGroupOpen = false;
        }
        catch
        {
            _faulted = true;
            throw;
        }
    }

    public void Dispose()
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            Volatile.Write(ref _disposed, true);
            _handle.ReleaseMemoryPressure();
            _handle.Dispose();
            if (Interlocked.CompareExchange(ref _busy, 1, 0) == 0)
            {
                try
                {
                    DisposeOutputSafe();
                }
                finally
                {
                    Volatile.Write(ref _busy, 0);
                }
            }
            return;
        }
        try
        {
            if (Volatile.Read(ref _disposed)) return;
            try
            {
                if (!_closed && !_faulted && !_handle.IsInvalid && !_handle.IsClosed)
                {
                    var addRef = false;
                    try
                    {
                        _handle.DangerousAddRef(ref addRef);
                        if (addRef)
                        {
                            _holdingHandleRef = true;
                            CloseCore();
                        }
                    }
                    finally
                    {
                        if (_holdingHandleRef)
                        {
                            _holdingHandleRef = false;
                            _handle.DangerousRelease();
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                Trace.TraceError("ParquetSharpRust disposal could not complete the file: {0}", exception);
            }
            finally
            {
                Volatile.Write(ref _disposed, true);
                _handle.ReleaseMemoryPressure();
                _handle.Dispose();
                DisposeOutputSafe();
            }
        }
        finally
        {
            Exit();
        }
    }

    private void DisposeOutputSafe()
    {
        try
        {
            _output.Dispose();
        }
        catch (Exception exception)
        {
            Trace.TraceError("ParquetSharpRust output cleanup failed: {0}", exception);
        }
    }

    private void Enter(bool allowClosed = false)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            throw new InvalidOperationException("Concurrent or reentrant writer operations are not supported.");
        }
        if (Volatile.Read(ref _disposed) || _faulted || (_closed && !allowClosed))
        {
            Exit();
            if (Volatile.Read(ref _disposed)) throw new ObjectDisposedException(nameof(ParquetFileWriter));
            throw new InvalidOperationException("The writer is closed or faulted.");
        }
        if (!allowClosed && (_handle.IsInvalid || _handle.IsClosed))
        {
            Volatile.Write(ref _busy, 0);
            throw new InvalidOperationException("The writer has been closed.");
        }
        if (!_handle.IsClosed && !_handle.IsInvalid)
        {
            var addRef = false;
            try
            {
                _handle.DangerousAddRef(ref addRef);
                if (!addRef)
                {
                    Volatile.Write(ref _busy, 0);
                    throw new InvalidOperationException("The writer has been closed.");
                }
                _holdingHandleRef = true;
            }
            catch (ObjectDisposedException)
            {
                if (addRef)
                {
                    _handle.DangerousRelease();
                }
                Volatile.Write(ref _busy, 0);
                if (Volatile.Read(ref _disposed)) throw new ObjectDisposedException(nameof(ParquetFileWriter));
                throw new InvalidOperationException("The writer has been closed.");
            }
            catch
            {
                if (addRef)
                {
                    _handle.DangerousRelease();
                }
                Volatile.Write(ref _busy, 0);
                throw;
            }
        }
        else
        {
            Volatile.Write(ref _busy, 0);
            if (Volatile.Read(ref _disposed)) throw new ObjectDisposedException(nameof(ParquetFileWriter));
            throw new InvalidOperationException("The writer has been closed.");
        }
    }

    private void Exit()
    {
        if (_holdingHandleRef)
        {
            _holdingHandleRef = false;
            _handle.DangerousRelease();
        }
        if (Volatile.Read(ref _disposed))
        {
            DisposeOutputSafe();
        }
        GC.KeepAlive(_handle);
        Volatile.Write(ref _busy, 0);
        if (Volatile.Read(ref _disposed) && Interlocked.CompareExchange(ref _busy, 1, 0) == 0)
        {
            try
            {
                DisposeOutputSafe();
            }
            finally
            {
                Volatile.Write(ref _busy, 0);
            }
        }
    }

    private void CheckGeneration(ulong generation)
    {
        if (generation != _generation)
        {
            throw new InvalidOperationException("The row group writer is stale.");
        }
    }

    private void Check(int status, sbyte* error, string operation, CancellationToken cancellationToken = default)
    {
        if (status != 0) _faulted = true;
        NativeException.Check(status, error, _output, operation, cancellationToken);
    }

    private static Column[] Validate(Column[] columns, Compression compression, bool nested = false)
    {
        if (columns == null) throw new ArgumentNullException(nameof(columns));
        if (columns.Length == 0) throw new ArgumentException("At least one column is required.", nameof(columns));
        if (compression != Compression.Uncompressed && compression != Compression.Snappy
            && compression != Compression.Gzip && compression != Compression.Brotli
            && compression != Compression.Zstd && compression != Compression.Lz4
            && compression != Compression.Lz4Frame)
        {
            throw new NotSupportedException($"Compression {compression} is not supported.");
        }
        var copy = (Column[])columns.Clone();
        HashSet<string>? uniqueNames = !nested && copy.Length > 8 ? new HashSet<string>(copy.Length, StringComparer.Ordinal) : null;
        for (var index = 0; index < copy.Length; ++index)
        {
            var column = copy[index] ?? throw new ArgumentException("Columns must not contain null.", nameof(columns));
            if (!nested)
            {
                if (uniqueNames != null)
                {
                    if (!uniqueNames.Add(column.Name))
                    {
                        throw new ArgumentException($"Duplicate column name '{column.Name}'.", nameof(columns));
                    }
                }
                else
                {
                    for (var prior = 0; prior < index; ++prior)
                    {
                        if (string.Equals(copy[prior].Name, column.Name, StringComparison.Ordinal))
                        {
                            throw new ArgumentException($"Duplicate column name '{column.Name}'.", nameof(columns));
                        }
                    }
                }
            }
            _ = Utf8.GetByteCount(column.Name.AsSpan());
        }
        return copy;
    }

    private static Stream GetOutputStream(OutputStream outputStream) =>
        (outputStream ?? throw new ArgumentNullException(nameof(outputStream))).Stream;

    private static bool GetLeaveOpen(OutputStream outputStream) =>
        (outputStream ?? throw new ArgumentNullException(nameof(outputStream))).LeaveOpen;

    internal long RegisteredMemoryPressureBytes => _handle.RegisteredMemoryPressureBytes;

    internal long CurrentRowGroupMemoryPressureBytes => _handle.CurrentRowGroupMemoryPressureBytes;

    internal WriterHandle Handle => _handle;

    private void* Pointer => (void*)_handle.DangerousGetHandle();
    private static readonly TextEncoding Utf8 = new UTF8Encoding(false, true);
    private static readonly IReadOnlyDictionary<string, string> EmptyMetadata =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(new Dictionary<string, string>());
    private readonly Column[] _columns;
    private readonly bool _hasExplicitColumns;
    private readonly SchemaDescriptor _schema;
    private readonly WriterProperties _writerProperties;
    private readonly NativeManagedOutputStream _output;
    private readonly WriterHandle _handle;
    private readonly IReadOnlyDictionary<string, string>? _metadata;
    private readonly long[] _columnRows;
    private long _currentRowGroupMaxRows;
    private long _ffiWriteCalls = 1;
    private long _lastFlushedUncompressedBytes;
    private long _lastFlushedCompressedBytes;
    private TimeSpan _totalFlushDuration;
    private ulong _generation;
    private int _columnIndex = -1;
    private int _busy;
    private bool _rowGroupOpen;
    private bool _bufferedRowGroup;
    private bool _closed;
    private bool _faulted;
    private bool _disposed;
    private bool _holdingHandleRef;
    private JsonElement? _fileMetadata;
}
