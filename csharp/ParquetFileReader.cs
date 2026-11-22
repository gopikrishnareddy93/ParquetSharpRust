using System;
using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using ParquetSharpRust.IO;
using ParquetSharpRust.Interop;
using ParquetSharpRust.Interop.Generated;

namespace ParquetSharpRust;

public sealed unsafe class ParquetFileReader : IDisposable
{
    public ParquetFileReader(RandomAccessFile randomAccessFile)
    {
        if (randomAccessFile == null) throw new ArgumentNullException(nameof(randomAccessFile));
        Initialize(randomAccessFile.ReadAllBytes());
    }

    public ParquetFileReader(RandomAccessFile randomAccessFile, ReaderProperties readerProperties)
    {
        if (randomAccessFile == null) throw new ArgumentNullException(nameof(randomAccessFile));
        if (readerProperties == null) throw new ArgumentNullException(nameof(readerProperties));
        readerProperties.ValidateForMetadataRead();
        Initialize(
            ReadRandomAccessFile(randomAccessFile, readerProperties),
            readerProperties.FileDecryptionProperties,
            readerProperties.PageChecksumVerification);
    }

    public ParquetFileReader(string path)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        Initialize(File.ReadAllBytes(path));
    }

    public ParquetFileReader(string path, ReaderProperties readerProperties)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (readerProperties == null) throw new ArgumentNullException(nameof(readerProperties));
        readerProperties.ValidateForMetadataRead();
        using var stream = File.OpenRead(path);
        Initialize(
            ReadStream(stream, readerProperties),
            readerProperties.FileDecryptionProperties,
            readerProperties.PageChecksumVerification);
    }

    public ParquetFileReader(Stream stream, bool leaveOpen = false)
        : this(stream, ReaderProperties.GetDefaultReaderProperties(), leaveOpen) { }

    public ParquetFileReader(Stream stream, ReaderProperties readerProperties, bool leaveOpen = false)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        if (!stream.CanRead) throw new ArgumentException("The input stream must be readable.", nameof(stream));
        if (readerProperties == null) throw new ArgumentNullException(nameof(readerProperties));
        readerProperties.ValidateForMetadataRead();
        try
        {
            Initialize(
                ReadStream(stream, readerProperties),
                readerProperties.FileDecryptionProperties,
                readerProperties.PageChecksumVerification);
        }
        finally
        {
            if (!leaveOpen) stream.Dispose();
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
            groups[i], FileMetaData.Schema, i, ReadColumn, ReadVariant, ReadBloomFilter, _logicalTypeFactory, _logicalReadConverterFactory);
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
        _metadata.Dispose();
        _decryptionProperties?.Dispose();
        _decryptionProperties = null;
        _inputData = null;
    }

    private void Initialize(
        byte[] data,
        FileDecryptionProperties? decryptionProperties = null,
        bool pageChecksumVerification = false)
    {
        NativeAbi.Verify();
        _inputData = data;
        _decryptionProperties = decryptionProperties?.DeepClone();
        _pageChecksumVerification = pageChecksumVerification;
        try
        {
            var json = InvokeNativeReader(
                data,
                "Read Parquet metadata",
                "metadata",
                static (byte* dataPointer, nuint dataLength, PsrDecryptionOptions* optionsPointer,
                    byte** result, nuint* resultLength, sbyte** error) =>
                    Methods.psr_reader_metadata_json_with_decryption(
                        dataPointer, dataLength, optionsPointer, result, resultLength, error));
            _metadata = JsonDocument.Parse(json);
            var metadataSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(data.Length - 8, 4));
            if (metadataSize < 0 || metadataSize > data.Length - 8)
                throw new ParquetException("Parquet footer length is invalid.");
            _metadataSize = metadataSize;
        }
        catch
        {
            _metadata?.Dispose();
            _decryptionProperties?.Dispose();
            _decryptionProperties = null;
            _inputData = null;
            throw;
        }
    }

    private JsonDocument ReadColumn(int rowGroupIndex, int columnIndex)
    {
        ThrowIfDisposed();
        var data = _inputData ?? throw new ObjectDisposedException(nameof(ParquetFileReader));
        var verifyChecksums = _pageChecksumVerification ? (byte)1 : (byte)0;
        var json = InvokeNativeReader(
            data,
            "Read Parquet column",
            "column",
            (byte* dataPointer, nuint dataLength, PsrDecryptionOptions* optionsPointer,
                byte** result, nuint* resultLength, sbyte** error) =>
                Methods.psr_reader_column_json_with_options(
                    dataPointer, dataLength, (uint)rowGroupIndex, (uint)columnIndex,
                    optionsPointer, verifyChecksums, result, resultLength, error));
        return JsonDocument.Parse(json);
    }

    private VariantValue?[] ReadVariant(int rowGroupIndex, int firstColumnIndex)
    {
        ThrowIfDisposed();
        var data = _inputData ?? throw new ObjectDisposedException(nameof(ParquetFileReader));
        var verifyChecksums = _pageChecksumVerification ? (byte)1 : (byte)0;
        var bytes = InvokeNativeReader(
            data,
            "Read Parquet Variant",
            "Variant",
            (byte* dataPointer, nuint dataLength, PsrDecryptionOptions* optionsPointer,
                byte** result, nuint* resultLength, sbyte** error) =>
                Methods.psr_reader_variant_with_options(
                    dataPointer, dataLength, (uint)rowGroupIndex, (uint)firstColumnIndex,
                    optionsPointer, verifyChecksums, result, resultLength, error));
        return VariantValue.UnpackBatch(bytes);
    }

    private byte[] ReadBloomFilter(int rowGroupIndex, int columnIndex)
    {
        ThrowIfDisposed();
        var data = _inputData ?? throw new ObjectDisposedException(nameof(ParquetFileReader));
        return InvokeNativeReader(
            data,
            "Read Parquet Bloom filter",
            "Bloom filter",
            (byte* dataPointer, nuint dataLength, PsrDecryptionOptions* optionsPointer,
                byte** result, nuint* resultLength, sbyte** error) =>
                Methods.psr_reader_bloom_filter_with_decryption(
                    dataPointer, dataLength, (uint)rowGroupIndex, (uint)columnIndex,
                    optionsPointer, result, resultLength, error));
    }

    private delegate int NativeBufferReader(
        byte* dataPointer,
        nuint dataLength,
        PsrDecryptionOptions* optionsPointer,
        byte** result,
        nuint* resultLength,
        sbyte** error);

    private byte[] InvokeNativeReader(
        byte[] data,
        string operationName,
        string payloadName,
        NativeBufferReader call)
    {
        using var decryptionScope = new EncryptionInterop(_decryptionProperties);
        fixed (byte* dataPointer = data)
        {
            var decryptionOptions = decryptionScope.Decryption;
            var optionsPointer = _decryptionProperties == null ? null : &decryptionOptions;
            byte* result = null;
            nuint resultLength = 0;
            sbyte* error = null;
            var status = call(dataPointer, (nuint)data.Length, optionsPointer, &result, &resultLength, &error);
            try
            {
                decryptionScope.Check(status, error, operationName);
                if (result == null) throw new ParquetException($"Native reader returned no {payloadName} data.");
                if (resultLength > int.MaxValue) throw new ParquetException($"Parquet {payloadName} snapshot exceeds the managed size limit.");
                var buffer = new byte[(int)resultLength];
                System.Runtime.InteropServices.Marshal.Copy((IntPtr)result, buffer, 0, buffer.Length);
                return buffer;
            }
            finally
            {
                Methods.psr_reader_buffer_free(result, resultLength);
            }
        }
    }

    private static byte[] ReadStream(Stream stream, ReaderProperties readerProperties)
    {
        var bufferSize = checked((int)readerProperties.BufferSize);
        using var buffer = new MemoryStream();
        var pool = readerProperties.MemoryPool;
        var temporary = pool.RentBuffer(bufferSize);
        try
        {
            int bytesRead;
            while ((bytesRead = stream.Read(temporary, 0, Math.Min(bufferSize, temporary.Length))) != 0)
                buffer.Write(temporary, 0, bytesRead);
        }
        finally
        {
            pool.ReturnBuffer(temporary);
        }
        return buffer.ToArray();
    }

    private static byte[] ReadRandomAccessFile(RandomAccessFile randomAccessFile, ReaderProperties readerProperties)
    {
        var length = randomAccessFile.Length;
        if (length > int.MaxValue) throw new IOException("The input file exceeds the managed size limit.");
        var data = new byte[(int)length];
        var offset = 0;
        var temporary = readerProperties.MemoryPool.RentBuffer(checked((int)readerProperties.BufferSize));
        try
        {
            while (offset < data.Length)
            {
                var count = Math.Min(Math.Min(checked((int)readerProperties.BufferSize), temporary.Length), data.Length - offset);
                var bytesRead = randomAccessFile.ReadAt(offset, temporary.AsSpan(0, count));
                if (bytesRead == 0) break;
                temporary.AsSpan(0, bytesRead).CopyTo(data.AsSpan(offset));
                offset += bytesRead;
            }
        }
        finally
        {
            readerProperties.MemoryPool.ReturnBuffer(temporary);
        }
        if (offset != data.Length) Array.Resize(ref data, offset);
        return data;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ParquetFileReader));
    }

    private JsonDocument _metadata = null!;
    private byte[]? _inputData;
    private LogicalTypeFactory _logicalTypeFactory = LogicalTypeFactory.Default;
    private LogicalReadConverterFactory _logicalReadConverterFactory = LogicalReadConverterFactory.Default;
    private FileDecryptionProperties? _decryptionProperties;
    private bool _pageChecksumVerification;
    private long _metadataSize;
    private bool _disposed;
}
