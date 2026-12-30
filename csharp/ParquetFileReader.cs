using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using ParquetSharpRust.IO;
using ParquetSharpRust.Interop;

namespace ParquetSharpRust;

public sealed class ParquetFileReader : IDisposable
{
    internal const long NonSeekableSpillThresholdBytes = 64L * 1024 * 1024;

    public ParquetFileReader(RandomAccessFile randomAccessFile)
        : this(randomAccessFile, CancellationToken.None) { }

    public ParquetFileReader(RandomAccessFile randomAccessFile, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (randomAccessFile == null) throw new ArgumentNullException(nameof(randomAccessFile));
        InitializeFromRandomAccessFile(randomAccessFile, readerProperties: null, cancellationToken);
    }

    public ParquetFileReader(RandomAccessFile randomAccessFile, ReaderProperties readerProperties)
        : this(randomAccessFile, readerProperties, CancellationToken.None) { }

    public ParquetFileReader(RandomAccessFile randomAccessFile, ReaderProperties readerProperties, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (randomAccessFile == null) throw new ArgumentNullException(nameof(randomAccessFile));
        if (readerProperties == null) throw new ArgumentNullException(nameof(readerProperties));
        readerProperties.ValidateForMetadataRead();
        InitializeFromRandomAccessFile(randomAccessFile, readerProperties, cancellationToken);
    }

    public ParquetFileReader(string path) : this(path, CancellationToken.None) { }

    public ParquetFileReader(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = ValidateAndResolveFilePath(path);
        InitializeFromPath(fullPath, decryptionProperties: null, pageChecksumVerification: false, deletePathOnClose: false,
            ReaderProperties.DefaultThriftContainerSizeLimit, ReaderProperties.DefaultThriftStringSizeLimit, cancellationToken);
    }

    public ParquetFileReader(string path, ReaderProperties readerProperties)
        : this(path, readerProperties, CancellationToken.None) { }

    public ParquetFileReader(string path, ReaderProperties readerProperties, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = ValidateAndResolveFilePath(path);
        if (readerProperties == null) throw new ArgumentNullException(nameof(readerProperties));
        readerProperties.ValidateForMetadataRead();
        InitializeFromPath(
            fullPath,
            readerProperties.FileDecryptionProperties,
            readerProperties.PageChecksumVerification,
            deletePathOnClose: false,
            readerProperties.ThriftContainerSizeLimit,
            readerProperties.ThriftStringSizeLimit,
            cancellationToken);
    }

    public ParquetFileReader(Stream stream, bool leaveOpen = false)
        : this(stream, ReaderProperties.GetDefaultReaderProperties(), leaveOpen) { }

    public ParquetFileReader(Stream stream, bool leaveOpen, CancellationToken cancellationToken)
        : this(stream, ReaderProperties.GetDefaultReaderProperties(), leaveOpen, cancellationToken) { }

    public ParquetFileReader(Stream stream, ReaderProperties readerProperties, bool leaveOpen = false)
        : this(stream, readerProperties, leaveOpen, CancellationToken.None) { }

    public ParquetFileReader(Stream stream, ReaderProperties readerProperties, bool leaveOpen, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        if (!stream.CanRead) throw new ArgumentException("The input stream must be readable.", nameof(stream));
        if (readerProperties == null) throw new ArgumentNullException(nameof(readerProperties));
        readerProperties.ValidateForMetadataRead();
        if (stream.CanSeek)
        {
            InitializeFromSeekableStream(stream, readerProperties, leaveOpen, cancellationToken);
        }
        else
        {
            InitializeFromNonSeekableStream(stream, readerProperties, leaveOpen, cancellationToken);
        }
    }

    public FileMetaData FileMetaData
    {
        get
        {
            ThrowIfDisposed();
            return new FileMetaData(_metadata.RootElement, _metadataSize);
        }
    }

    public LogicalTypeFactory LogicalTypeFactory
    {
        get => _logicalTypeFactory;
        set => _logicalTypeFactory = value ?? throw new ArgumentNullException(nameof(value));
    }
    public LogicalReadConverterFactory LogicalReadConverterFactory
    {
        get => _logicalReadConverterFactory;
        set => _logicalReadConverterFactory = value ?? throw new ArgumentNullException(nameof(value));
    }

    public RowGroupReader RowGroup(int i)
    {
        ThrowIfDisposed();
        var groups = _metadata.RootElement.GetProperty("rowGroups");
        if ((uint)i >= (uint)groups.GetArrayLength()) throw new ArgumentOutOfRangeException(nameof(i));
        return new RowGroupReader(
            groups[i], FileMetaData.Schema, i, ReadColumn, ReadVariant, ReadBloomFilter, _logicalTypeFactory, _logicalReadConverterFactory, this);
    }

    public ReaderMetricsSnapshot GetMetricsSnapshot()
    {
        ThrowIfDisposed();
        return new ReaderMetricsSnapshot(
            TotalRowsRead: _totalRowsRead,
            RowGroupsRead: _rowGroupsRead.Count,
            ColumnsRead: _columnsRead,
            TotalUncompressedBytes: _totalUncompressedBytes,
            TotalCompressedBytes: _totalCompressedBytes,
            FfiReadCalls: _ffiReadCalls,
            ManagedStreamBytesRead: _managedStreamBytesRead + (_handle?.SourceBytesRead ?? 0),
            TotalReadDuration: _totalReadDuration);
    }

    internal void OnColumnRowsRead(int rowGroupIndex, long columnRowsRead)
    {
        if ((uint)rowGroupIndex >= (uint)_rowGroupRowsRead.Length) return;
        if (columnRowsRead > _rowGroupRowsRead[rowGroupIndex])
        {
            var delta = columnRowsRead - _rowGroupRowsRead[rowGroupIndex];
            _rowGroupRowsRead[rowGroupIndex] = columnRowsRead;
            _totalRowsRead = checked(_totalRowsRead + delta);
            ParquetSharpRustTelemetry.RecordReaderRows(delta);
        }
    }

    public ColumnIndex? GetColumnIndex(int rowGroupIndex, int columnIndex) =>
        RowGroup(rowGroupIndex).GetColumnIndex(columnIndex);

    public OffsetIndex? GetOffsetIndex(int rowGroupIndex, int columnIndex) =>
        RowGroup(rowGroupIndex).GetOffsetIndex(columnIndex);

    public void Close() => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _metadata?.Dispose();
        _handle?.Dispose();
        _handle = null;
        _decryptionProperties?.Dispose();
        _decryptionProperties = null;
    }

    private void InitializeFromPath(
        string fullPath,
        FileDecryptionProperties? decryptionProperties,
        bool pageChecksumVerification,
        bool deletePathOnClose,
        int thriftContainerSizeLimit,
        int thriftStringSizeLimit,
        CancellationToken cancellationToken = default)
    {
        var startTimestamp = Stopwatch.GetTimestamp();
        _decryptionProperties = decryptionProperties?.DeepClone();
        try
        {
            ++_ffiReadCalls;
            _handle = ReaderHandle.CreateFromPath(
                fullPath,
                _decryptionProperties,
                pageChecksumVerification,
                deletePathOnClose,
                thriftContainerSizeLimit,
                thriftStringSizeLimit,
                out _metadata,
                out _metadataSize,
                cancellationToken);
            _rowGroupRowsRead = new long[_metadata.RootElement.GetProperty("rowGroups").GetArrayLength()];
        }
        catch
        {
            _metadata?.Dispose();
            _handle?.Dispose();
            _handle = null;
            _decryptionProperties?.Dispose();
            _decryptionProperties = null;
            throw;
        }
        finally
        {
            _totalReadDuration += Stopwatch.GetElapsedTime(startTimestamp);
        }
    }

    private void InitializeFromRandomAccessFile(
        RandomAccessFile randomAccessFile,
        ReaderProperties? readerProperties,
        CancellationToken cancellationToken)
    {
        var startTimestamp = Stopwatch.GetTimestamp();
        _decryptionProperties = readerProperties?.FileDecryptionProperties?.DeepClone();
        var pageChecksumVerification = readerProperties?.PageChecksumVerification ?? false;
        var source = new NativeRandomAccessSource(randomAccessFile, readerProperties);
        try
        {
            ++_ffiReadCalls;
            _handle = ReaderHandle.CreateFromCallbacks(
                source,
                _decryptionProperties,
                pageChecksumVerification,
                readerProperties?.ThriftContainerSizeLimit ?? ReaderProperties.DefaultThriftContainerSizeLimit,
                readerProperties?.ThriftStringSizeLimit ?? ReaderProperties.DefaultThriftStringSizeLimit,
                out _metadata,
                out _metadataSize,
                cancellationToken);
            _rowGroupRowsRead = new long[_metadata.RootElement.GetProperty("rowGroups").GetArrayLength()];
        }
        catch
        {
            _metadata?.Dispose();
            _handle?.Dispose();
            _handle = null;
            source.Dispose();
            _decryptionProperties?.Dispose();
            _decryptionProperties = null;
            throw;
        }
        finally
        {
            _totalReadDuration += Stopwatch.GetElapsedTime(startTimestamp);
        }
    }

    private void InitializeFromSeekableStream(
        Stream stream,
        ReaderProperties readerProperties,
        bool leaveOpen,
        CancellationToken cancellationToken)
    {
        var startTimestamp = Stopwatch.GetTimestamp();
        _decryptionProperties = readerProperties.FileDecryptionProperties?.DeepClone();
        var pageChecksumVerification = readerProperties.PageChecksumVerification;
        var source = new NativeRandomAccessSource(stream, leaveOpen, readerProperties);
        try
        {
            ++_ffiReadCalls;
            _handle = ReaderHandle.CreateFromCallbacks(
                source,
                _decryptionProperties,
                pageChecksumVerification,
                readerProperties.ThriftContainerSizeLimit,
                readerProperties.ThriftStringSizeLimit,
                out _metadata,
                out _metadataSize,
                cancellationToken);
            _rowGroupRowsRead = new long[_metadata.RootElement.GetProperty("rowGroups").GetArrayLength()];
        }
        catch
        {
            _metadata?.Dispose();
            _handle?.Dispose();
            _handle = null;
            source.Dispose();
            _decryptionProperties?.Dispose();
            _decryptionProperties = null;
            throw;
        }
        finally
        {
            _totalReadDuration += Stopwatch.GetElapsedTime(startTimestamp);
        }
    }

    private void InitializeFromNonSeekableStream(
        Stream stream,
        ReaderProperties readerProperties,
        bool leaveOpen,
        CancellationToken cancellationToken)
    {
        var bufferSize = checked((int)Math.Clamp(readerProperties.BufferSize, 1, 64 * 1024 * 1024));
        var pool = readerProperties.MemoryPool;
        var temporary = pool.RentBuffer(bufferSize);
        MemoryStream? inMemory = new MemoryStream();
        FileStream? spillStream = null;
        string? spillPath = null;
        try
        {
            int bytesRead;
            var maxRead = Math.Min(bufferSize, temporary.Length);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                bytesRead = stream.Read(temporary, 0, maxRead);
                if (bytesRead == 0) break;
                _managedStreamBytesRead = checked(_managedStreamBytesRead + bytesRead);
                if (spillStream == null)
                {
                    if (inMemory!.Length + bytesRead <= NonSeekableSpillThresholdBytes)
                    {
                        inMemory.Write(temporary, 0, bytesRead);
                    }
                    else
                    {
                        spillPath = Path.Combine(
                            Path.GetTempPath(),
                            $"parquetsharprust-stream-{Guid.NewGuid():N}.parquet");
                        if (OperatingSystem.IsWindows())
                        {
                            spillStream = new FileStream(spillPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024);
                        }
                        else
                        {
                            spillStream = new FileStream(spillPath, new FileStreamOptions
                            {
                                Mode = FileMode.CreateNew,
                                Access = FileAccess.Write,
                                Share = FileShare.None,
                                BufferSize = 64 * 1024,
                                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                            });
                        }
                        if (inMemory.TryGetBuffer(out var bufferedSegment) && bufferedSegment.Count > 0)
                        {
                            spillStream.Write(bufferedSegment.Array!, bufferedSegment.Offset, bufferedSegment.Count);
                        }
                        inMemory.Dispose();
                        inMemory = null;
                        spillStream.Write(temporary, 0, bytesRead);
                    }
                }
                else
                {
                    spillStream.Write(temporary, 0, bytesRead);
                }
            }

            if (spillStream != null)
            {
                spillStream.Dispose();
                spillStream = null;
                var pathToOpen = spillPath!;
                InitializeFromPath(
                    pathToOpen,
                    readerProperties.FileDecryptionProperties,
                    readerProperties.PageChecksumVerification,
                    deletePathOnClose: true,
                    readerProperties.ThriftContainerSizeLimit,
                    readerProperties.ThriftStringSizeLimit,
                    cancellationToken);
                spillPath = null; // Ownership transferred to InitializeFromPath
            }
            else
            {
                ReadOnlySpan<byte> span = ReadOnlySpan<byte>.Empty;
                if (inMemory!.TryGetBuffer(out var segment))
                {
                    span = segment.AsSpan();
                }
                InitializeFromBytes(
                    span,
                    readerProperties.FileDecryptionProperties,
                    readerProperties.PageChecksumVerification,
                    readerProperties.ThriftContainerSizeLimit,
                    readerProperties.ThriftStringSizeLimit,
                    cancellationToken);
            }
        }
        finally
        {
            spillStream?.Dispose();
            inMemory?.Dispose();
            pool.ReturnBuffer(temporary);
            if (spillPath != null)
            {
                try
                {
                    if (File.Exists(spillPath))
                        File.Delete(spillPath);
                }
                catch
                {
                    // Best-effort cleanup if streaming failed before handle creation.
                }
            }
            if (!leaveOpen)
            {
                stream.Dispose();
            }
        }
    }

    private void InitializeFromBytes(
        ReadOnlySpan<byte> data,
        FileDecryptionProperties? decryptionProperties,
        bool pageChecksumVerification,
        int thriftContainerSizeLimit,
        int thriftStringSizeLimit,
        CancellationToken cancellationToken)
    {
        var startTimestamp = Stopwatch.GetTimestamp();
        _decryptionProperties = decryptionProperties?.DeepClone();
        try
        {
            ++_ffiReadCalls;
            _handle = ReaderHandle.CreateFromBytes(
                data,
                _decryptionProperties,
                pageChecksumVerification,
                thriftContainerSizeLimit,
                thriftStringSizeLimit,
                out _metadata,
                out _metadataSize,
                cancellationToken);
            _rowGroupRowsRead = new long[_metadata.RootElement.GetProperty("rowGroups").GetArrayLength()];
        }
        catch
        {
            _metadata?.Dispose();
            _handle?.Dispose();
            _handle = null;
            _decryptionProperties?.Dispose();
            _decryptionProperties = null;
            throw;
        }
        finally
        {
            _totalReadDuration += Stopwatch.GetElapsedTime(startTimestamp);
        }
    }

    private static string ValidateAndResolveFilePath(string path)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("The path is empty.", nameof(path));
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            throw new DirectoryNotFoundException($"Could not find a part of the path '{fullPath}'.");
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Could not find file '{fullPath}'.", fullPath);
        return fullPath;
    }

    private ColumnReader ReadColumn(
        int rowGroupIndex,
        int columnIndex,
        ColumnDescriptor descriptor,
        LogicalTypeFactory logicalTypeFactory,
        LogicalReadConverterFactory logicalReadConverterFactory,
        Func<ColumnChunkMetaData> columnChunkMetaDataFactory,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        var handle = _handle ?? throw new ObjectDisposedException(nameof(ParquetFileReader));
        var startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            ++_ffiReadCalls;
            var reader = handle.ReadColumn(
                rowGroupIndex,
                columnIndex,
                descriptor,
                logicalTypeFactory,
                logicalReadConverterFactory,
                this,
                columnChunkMetaDataFactory,
                cancellationToken);
            RecordColumnChunkRead(rowGroupIndex, columnIndex);
            return reader;
        }
        finally
        {
            _totalReadDuration += Stopwatch.GetElapsedTime(startTimestamp);
        }
    }

    private VariantValue?[] ReadVariant(int rowGroupIndex, int firstColumnIndex)
    {
        ThrowIfDisposed();
        var handle = _handle ?? throw new ObjectDisposedException(nameof(ParquetFileReader));
        var startTimestamp = Stopwatch.GetTimestamp();
        byte[] bytes;
        try
        {
            ++_ffiReadCalls;
            bytes = handle.ReadVariant(rowGroupIndex, firstColumnIndex);
        }
        finally
        {
            _totalReadDuration += Stopwatch.GetElapsedTime(startTimestamp);
        }
        RecordColumnChunkRead(rowGroupIndex, firstColumnIndex);
        var values = VariantValue.UnpackBatch(bytes);
        OnColumnRowsRead(rowGroupIndex, values.LongLength);
        return values;
    }

    private void RecordColumnChunkRead(int rowGroupIndex, int columnIndex)
    {
        _rowGroupsRead.Add(rowGroupIndex);
        ++_columnsRead;
        var rowGroups = _metadata.RootElement.GetProperty("rowGroups");
        if ((uint)rowGroupIndex < (uint)rowGroups.GetArrayLength())
        {
            var columns = rowGroups[rowGroupIndex].GetProperty("columns");
            if ((uint)columnIndex < (uint)columns.GetArrayLength())
            {
                var column = columns[columnIndex];
                if (column.TryGetProperty("totalUncompressedSize", out var uncompressed))
                {
                    _totalUncompressedBytes = checked(_totalUncompressedBytes + Math.Max(0L, uncompressed.GetInt64()));
                }
                if (column.TryGetProperty("totalCompressedSize", out var compressed))
                {
                    _totalCompressedBytes = checked(_totalCompressedBytes + Math.Max(0L, compressed.GetInt64()));
                }
            }
        }
    }

    private byte[] ReadBloomFilter(int rowGroupIndex, int columnIndex)
    {
        ThrowIfDisposed();
        var handle = _handle ?? throw new ObjectDisposedException(nameof(ParquetFileReader));
        var startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            ++_ffiReadCalls;
            return handle.ReadBloomFilter(rowGroupIndex, columnIndex);
        }
        finally
        {
            _totalReadDuration += Stopwatch.GetElapsedTime(startTimestamp);
        }
    }

    internal Apache.Arrow.RecordBatch ReadArrowBatch(
        int rowGroupIndex,
        int rowOffset,
        int maxRows,
        ReadOnlySpan<nuint> leafIndices,
        Apache.Arrow.Schema? targetSchema,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var handle = _handle ?? throw new ObjectDisposedException(nameof(ParquetFileReader));
        var startTimestamp = Stopwatch.GetTimestamp();
        Apache.Arrow.RecordBatch batch;
        try
        {
            ++_ffiReadCalls;
            batch = handle.ReadArrowBatch(rowGroupIndex, rowOffset, maxRows, leafIndices, targetSchema, cancellationToken);
        }
        finally
        {
            _totalReadDuration += Stopwatch.GetElapsedTime(startTimestamp);
        }

        if (rowOffset == 0)
        {
            foreach (var leafIndex in leafIndices)
            {
                RecordColumnChunkRead(rowGroupIndex, checked((int)leafIndex));
            }
        }
        OnColumnRowsRead(rowGroupIndex, checked((long)rowOffset + batch.Length));
        return batch;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ParquetFileReader));
    }

    private JsonDocument _metadata = null!;
    private ReaderHandle? _handle;
    private LogicalTypeFactory _logicalTypeFactory = LogicalTypeFactory.Default;
    private LogicalReadConverterFactory _logicalReadConverterFactory = LogicalReadConverterFactory.Default;
    private FileDecryptionProperties? _decryptionProperties;
    private long _metadataSize;
    private readonly HashSet<int> _rowGroupsRead = new();
    private long[] _rowGroupRowsRead = Array.Empty<long>();
    private long _totalRowsRead;
    private int _columnsRead;
    private long _totalUncompressedBytes;
    private long _totalCompressedBytes;
    private long _ffiReadCalls;
    private long _managedStreamBytesRead;
    private TimeSpan _totalReadDuration;
    private bool _disposed;
}
