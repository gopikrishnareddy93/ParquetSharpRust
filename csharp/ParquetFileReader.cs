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
        Initialize(ReadRandomAccessFile(randomAccessFile, readerProperties), readerProperties.FileDecryptionProperties);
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
        Initialize(ReadStream(stream, readerProperties), readerProperties.FileDecryptionProperties);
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
            Initialize(ReadStream(stream, readerProperties), readerProperties.FileDecryptionProperties);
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
        return new RowGroupReader(groups[i], FileMetaData.Schema, i, ReadColumn, ReadVariant);
    }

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

    private void Initialize(byte[] data, FileDecryptionProperties? decryptionProperties = null)
    {
        NativeAbi.Verify();
        _inputData = data;
        _decryptionProperties = decryptionProperties?.DeepClone();
        try
        {
            using var decryptionScope = new EncryptionInterop(_decryptionProperties);
            fixed (byte* dataPointer = data)
            {
                var decryptionOptions = decryptionScope.Decryption;
                var optionsPointer = _decryptionProperties == null ? null : &decryptionOptions;
                byte* result = null;
                nuint resultLength = 0;
                sbyte* error = null;
                var status = Methods.psr_reader_metadata_json_with_decryption(
                    dataPointer, (nuint)data.Length, optionsPointer, &result, &resultLength, &error);
                try
                {
                    decryptionScope.Check(status, error, "Read Parquet metadata");
                    if (result == null) throw new ParquetException("Native reader returned no metadata.");
                    if (resultLength > int.MaxValue) throw new ParquetException("Parquet metadata snapshot exceeds the managed size limit.");
                    var json = new byte[(int)resultLength];
                    System.Runtime.InteropServices.Marshal.Copy((IntPtr)result, json, 0, json.Length);
                    _metadata = JsonDocument.Parse(json);
                    var metadataSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(data.Length - 8, 4));
                    if (metadataSize < 0 || metadataSize > data.Length - 8)
                        throw new ParquetException("Parquet footer length is invalid.");
                    _metadataSize = metadataSize;
                }
                finally
                {
                    Methods.psr_reader_buffer_free(result, resultLength);
                }
            }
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
        using var decryptionScope = new EncryptionInterop(_decryptionProperties);
        fixed (byte* dataPointer = data)
        {
            var decryptionOptions = decryptionScope.Decryption;
            var optionsPointer = _decryptionProperties == null ? null : &decryptionOptions;
            byte* result = null;
            nuint resultLength = 0;
            sbyte* error = null;
            var status = Methods.psr_reader_column_json_with_decryption(
                dataPointer, (nuint)data.Length, (uint)rowGroupIndex, (uint)columnIndex,
                optionsPointer, &result, &resultLength, &error);
            try
            {
                decryptionScope.Check(status, error, "Read Parquet column");
                if (result == null) throw new ParquetException("Native reader returned no column data.");
                if (resultLength > int.MaxValue) throw new ParquetException("Parquet column snapshot exceeds the managed size limit.");
                var json = new byte[(int)resultLength];
                System.Runtime.InteropServices.Marshal.Copy((IntPtr)result, json, 0, json.Length);
                return JsonDocument.Parse(json);
            }
            finally
            {
                Methods.psr_reader_buffer_free(result, resultLength);
            }
        }
    }

    private VariantValue?[] ReadVariant(int rowGroupIndex, int firstColumnIndex)
    {
        ThrowIfDisposed();
        var data = _inputData ?? throw new ObjectDisposedException(nameof(ParquetFileReader));
        using var decryptionScope = new EncryptionInterop(_decryptionProperties);
        fixed (byte* dataPointer = data)
        {
            var decryptionOptions = decryptionScope.Decryption;
            var optionsPointer = _decryptionProperties == null ? null : &decryptionOptions;
            byte* result = null;
            nuint resultLength = 0;
            sbyte* error = null;
            var status = Methods.psr_reader_variant_with_decryption(
                dataPointer, (nuint)data.Length, (uint)rowGroupIndex, (uint)firstColumnIndex,
                optionsPointer, &result, &resultLength, &error);
            try
            {
                decryptionScope.Check(status, error, "Read Parquet Variant");
                if (result == null) throw new ParquetException("Native reader returned no Variant data.");
                if (resultLength > int.MaxValue) throw new ParquetException("Parquet Variant snapshot exceeds the managed size limit.");
                var span = new ReadOnlySpan<byte>(result, (int)resultLength);
                return VariantValue.UnpackBatch(span);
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
    private long _metadataSize;
    private bool _disposed;
}
