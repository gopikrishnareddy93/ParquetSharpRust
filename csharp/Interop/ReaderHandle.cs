using System;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using ParquetSharpRust.IO;
using ParquetSharpRust.Interop.Generated;

namespace ParquetSharpRust.Interop;

internal sealed unsafe class NativeRandomAccessSource : IDisposable
{
    private const int DefaultBufferSize = 16384;
    private const int MaxDirectChunkBytes = 64 * 1024 * 1024;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ReadAtCallback(
        void* context,
        ulong position,
        byte* buffer,
        nuint length,
        nuint* bytesRead);

    internal NativeRandomAccessSource(
        Stream stream,
        bool leaveOpen,
        ReaderProperties? readerProperties)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _leaveOpen = leaveOpen;
        var length = stream.Length;
        if (length < 0)
            throw new IOException("The input stream reported a negative length.");
        Length = (ulong)length;
        if (readerProperties != null)
        {
            _memoryPool = readerProperties.MemoryPool;
            _bufferSize = checked((int)Math.Clamp(readerProperties.BufferSize, 1, MaxDirectChunkBytes));
            _useTemporaryPoolBuffer =
                _bufferSize != DefaultBufferSize ||
                (stream.GetType() != typeof(MemoryStream) && stream.GetType() != typeof(FileStream));
        }
        else
        {
            _bufferSize = MaxDirectChunkBytes;
        }
        Callback = ReadAt;
    }

    internal NativeRandomAccessSource(
        RandomAccessFile randomAccessFile,
        ReaderProperties? readerProperties)
    {
        _randomAccessFile = randomAccessFile ?? throw new ArgumentNullException(nameof(randomAccessFile));
        _leaveOpen = true;
        var length = randomAccessFile.Length;
        if (length < 0)
            throw new IOException("The random access file reported a negative length.");
        Length = (ulong)length;
        if (readerProperties != null)
        {
            _memoryPool = readerProperties.MemoryPool;
            _bufferSize = checked((int)Math.Clamp(readerProperties.BufferSize, 1, MaxDirectChunkBytes));
            _useTemporaryPoolBuffer = _bufferSize != DefaultBufferSize;
        }
        else
        {
            _bufferSize = MaxDirectChunkBytes;
        }
        Callback = ReadAt;
    }

    internal ulong Length { get; }
    internal ReadAtCallback Callback { get; }
    internal long BytesRead => Interlocked.Read(ref _bytesRead);

    internal void ThrowIfFailed()
    {
        if (_failure != null)
        {
            var failure = _failure;
            _failure = null;
            failure.Throw();
        }
    }

    private int ReadAt(void* context, ulong position, byte* buffer, nuint length, nuint* bytesRead)
    {
        *bytesRead = 0;
        if (_failure != null) return -1;
        if (length == 0) return 0;

        try
        {
            if (position > long.MaxValue)
                throw new IOException("Read position exceeds the maximum supported stream offset.");

            nuint totalRead = 0;
            if (_useTemporaryPoolBuffer && _memoryPool != null)
            {
                var temporary = _memoryPool.RentBuffer(_bufferSize);
                try
                {
                    var maxChunk = Math.Min(_bufferSize, temporary.Length);
                    while (totalRead < length)
                    {
                        var toRead = (int)Math.Min((ulong)maxChunk, (ulong)(length - totalRead));
                        var currentPos = checked((long)position + (long)totalRead);
                        int read;
                        if (_randomAccessFile != null)
                        {
                            read = _randomAccessFile.ReadAt(currentPos, temporary.AsSpan(0, toRead));
                        }
                        else
                        {
                            lock (_gate)
                            {
                                _stream!.Position = currentPos;
                                read = _stream.Read(temporary, 0, toRead);
                            }
                        }

                        if (read < 0 || read > toRead)
                            throw new IOException("The input source returned an invalid read count.");
                        if (read == 0) break;
                        temporary.AsSpan(0, read).CopyTo(new Span<byte>(buffer + totalRead, read));
                        totalRead += (nuint)read;
                        Interlocked.Add(ref _bytesRead, read);
                    }
                }
                finally
                {
                    _memoryPool.ReturnBuffer(temporary);
                }
            }
            else
            {
                while (totalRead < length)
                {
                    var toRead = (int)Math.Min((ulong)MaxDirectChunkBytes, (ulong)(length - totalRead));
                    var currentPos = checked((long)position + (long)totalRead);
                    var destination = new Span<byte>(buffer + totalRead, toRead);
                    int read;
                    if (_randomAccessFile != null)
                    {
                        read = _randomAccessFile.ReadAt(currentPos, destination);
                    }
                    else
                    {
                        lock (_gate)
                        {
                            _stream!.Position = currentPos;
                            read = _stream.Read(destination);
                        }
                    }

                    if (read < 0 || read > toRead)
                        throw new IOException("The input source returned an invalid read count.");
                    if (read == 0) break;
                    totalRead += (nuint)read;
                    Interlocked.Add(ref _bytesRead, read);
                }
            }

            *bytesRead = totalRead;
            return 0;
        }
        catch (Exception exception)
        {
            _failure = ExceptionDispatchInfo.Capture(exception);
            return -1;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (_stream != null && !_leaveOpen)
        {
            _stream.Dispose();
        }
        GC.KeepAlive(Callback);
    }

    private readonly Stream? _stream;
    private readonly RandomAccessFile? _randomAccessFile;
    private readonly bool _leaveOpen;
    private readonly MemoryPool? _memoryPool;
    private readonly int _bufferSize;
    private readonly bool _useTemporaryPoolBuffer;
    private readonly object _gate = new();
    private long _bytesRead;
    private ExceptionDispatchInfo? _failure;
    private int _disposed;
}

internal sealed unsafe class ReaderHandle : SafeHandle
{
    internal const long MemoryPressureThresholdBytes = 16L * 1024 * 1024;

    private ReaderHandle(
        NativeRandomAccessSource? source,
        EncryptionInterop? decryption,
        long memoryPressureBytes,
        string? tempFilePath)
        : base(IntPtr.Zero, ownsHandle: true)
    {
        _source = source;
        _decryption = decryption;
        _memoryPressureBytes = memoryPressureBytes >= MemoryPressureThresholdBytes ? memoryPressureBytes : 0;
        _tempFilePath = tempFilePath;
    }

    public override bool IsInvalid => handle == IntPtr.Zero;

    internal long SourceBytesRead => _source?.BytesRead ?? 0;

    internal static ReaderHandle CreateFromPath(
        string path,
        FileDecryptionProperties? decryptionProperties,
        bool pageChecksumVerification,
        bool deletePathOnClose,
        int thriftContainerSizeLimit,
        int thriftStringSizeLimit,
        out JsonDocument metadata,
        out long footerSize,
        CancellationToken cancellationToken = default)
    {
        NativeAbi.Verify();
        var decryptionScope = decryptionProperties == null ? null : new EncryptionInterop(decryptionProperties);
        var readerHandle = new ReaderHandle(
            source: null,
            decryption: decryptionScope,
            memoryPressureBytes: 0,
            tempFilePath: deletePathOnClose ? path : null);
        try
        {
            var pathBytes = new UTF8Encoding(false, true).GetBytes(path);
            void* nativeReader = null;
            byte* metadataPtr = null;
            nuint metadataLen = 0;
            sbyte* error = null;
            byte flag = 0;
            using var cancellation = new NativeCancellation(cancellationToken, &flag);
            fixed (byte* pathPtr = pathBytes)
            {
                var decryptionOptions = decryptionScope?.Decryption ?? default;
                var optionsPtr = decryptionScope == null ? null : &decryptionOptions;
                var status = Methods.psr_reader_create_from_path(
                    pathPtr,
                    (nuint)pathBytes.Length,
                    optionsPtr,
                    (uint)thriftContainerSizeLimit,
                    (uint)thriftStringSizeLimit,
                    &nativeReader,
                    &metadataPtr,
                    &metadataLen,
                    cancellation.Flag,
                    &error);
                ParquetSharpRustTelemetry.RecordFfiCall();
                try
                {
                    CheckStatus(status, error, decryptionScope, source: null, "Read Parquet metadata", cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    readerHandle.SetHandle((IntPtr)nativeReader);
                    nativeReader = null;
                    readerHandle.ConfigureHandle(pageChecksumVerification, out footerSize);
                    metadata = ParseMetadata(metadataPtr, metadataLen);
                    return readerHandle;
                }
                finally
                {
                    if (nativeReader != null)
                        Methods.psr_reader_free(nativeReader);
                    Methods.psr_reader_buffer_free(metadataPtr, metadataLen);
                }
            }
        }
        catch
        {
            readerHandle.Dispose();
            throw;
        }
    }

    internal static ReaderHandle CreateFromBytes(
        ReadOnlySpan<byte> data,
        FileDecryptionProperties? decryptionProperties,
        bool pageChecksumVerification,
        int thriftContainerSizeLimit,
        int thriftStringSizeLimit,
        out JsonDocument metadata,
        out long footerSize,
        CancellationToken cancellationToken = default)
    {
        NativeAbi.Verify();
        var decryptionScope = decryptionProperties == null ? null : new EncryptionInterop(decryptionProperties);
        var readerHandle = new ReaderHandle(
            source: null,
            decryption: decryptionScope,
            memoryPressureBytes: data.Length,
            tempFilePath: null);
        try
        {
            void* nativeReader = null;
            byte* metadataPtr = null;
            nuint metadataLen = 0;
            sbyte* error = null;
            byte flag = 0;
            using var cancellation = new NativeCancellation(cancellationToken, &flag);
            fixed (byte* dataPtr = data)
            {
                var decryptionOptions = decryptionScope?.Decryption ?? default;
                var optionsPtr = decryptionScope == null ? null : &decryptionOptions;
                var status = Methods.psr_reader_create_from_bytes(
                    dataPtr,
                    (nuint)data.Length,
                    optionsPtr,
                    (uint)thriftContainerSizeLimit,
                    (uint)thriftStringSizeLimit,
                    &nativeReader,
                    &metadataPtr,
                    &metadataLen,
                    cancellation.Flag,
                    &error);
                ParquetSharpRustTelemetry.RecordFfiCall();
                try
                {
                    CheckStatus(status, error, decryptionScope, source: null, "Read Parquet metadata", cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    readerHandle.SetHandle((IntPtr)nativeReader);
                    nativeReader = null;
                    if (readerHandle._memoryPressureBytes > 0)
                    {
                        GC.AddMemoryPressure(readerHandle._memoryPressureBytes);
                        readerHandle._memoryPressureAdded = true;
                    }
                    readerHandle.ConfigureHandle(pageChecksumVerification, out footerSize);
                    metadata = ParseMetadata(metadataPtr, metadataLen);
                    return readerHandle;
                }
                finally
                {
                    if (nativeReader != null)
                        Methods.psr_reader_free(nativeReader);
                    Methods.psr_reader_buffer_free(metadataPtr, metadataLen);
                }
            }
        }
        catch
        {
            readerHandle.Dispose();
            throw;
        }
    }

    internal static ReaderHandle CreateFromCallbacks(
        NativeRandomAccessSource source,
        FileDecryptionProperties? decryptionProperties,
        bool pageChecksumVerification,
        int thriftContainerSizeLimit,
        int thriftStringSizeLimit,
        out JsonDocument metadata,
        out long footerSize,
        CancellationToken cancellationToken = default)
    {
        NativeAbi.Verify();
        var decryptionScope = decryptionProperties == null ? null : new EncryptionInterop(decryptionProperties);
        var readerHandle = new ReaderHandle(
            source: source,
            decryption: decryptionScope,
            memoryPressureBytes: 0,
            tempFilePath: null);
        try
        {
            void* nativeReader = null;
            byte* metadataPtr = null;
            nuint metadataLen = 0;
            sbyte* error = null;
            var decryptionOptions = decryptionScope?.Decryption ?? default;
            var optionsPtr = decryptionScope == null ? null : &decryptionOptions;
            var callbackPtr = (delegate* unmanaged[Cdecl]<void*, ulong, byte*, nuint, nuint*, int>)
                Marshal.GetFunctionPointerForDelegate(source.Callback);
            byte flag = 0;
            using var cancellation = new NativeCancellation(cancellationToken, &flag);
            var status = Methods.psr_reader_create_from_callbacks(
                null,
                callbackPtr,
                source.Length,
                optionsPtr,
                (uint)thriftContainerSizeLimit,
                (uint)thriftStringSizeLimit,
                &nativeReader,
                &metadataPtr,
                &metadataLen,
                cancellation.Flag,
                &error);
            ParquetSharpRustTelemetry.RecordFfiCall();
            try
            {
                CheckStatus(status, error, decryptionScope, source, "Read Parquet metadata", cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                readerHandle.SetHandle((IntPtr)nativeReader);
                nativeReader = null;
                readerHandle.ConfigureHandle(pageChecksumVerification, out footerSize);
                metadata = ParseMetadata(metadataPtr, metadataLen);
                return readerHandle;
            }
            finally
            {
                if (nativeReader != null)
                    Methods.psr_reader_free(nativeReader);
                Methods.psr_reader_buffer_free(metadataPtr, metadataLen);
                GC.KeepAlive(source);
            }
        }
        catch
        {
            readerHandle.Dispose();
            throw;
        }
    }

    internal ColumnReader ReadColumn(
        int rowGroupIndex,
        int columnIndex,
        ColumnDescriptor descriptor,
        LogicalTypeFactory? logicalTypeFactory,
        LogicalReadConverterFactory? logicalReadConverterFactory,
        ParquetFileReader? fileReader,
        Func<ColumnChunkMetaData>? columnChunkMetaDataFactory,
        CancellationToken cancellationToken = default)
    {
        var addedRef = false;
        try
        {
            DangerousAddRef(ref addedRef);
            byte* result = null;
            nuint resultLength = 0;
            sbyte* error = null;
            byte flag = 0;
            using var cancellation = new NativeCancellation(cancellationToken, &flag);
            var status = Methods.psr_reader_handle_column_binary(
                (void*)DangerousGetHandle(),
                (nuint)rowGroupIndex,
                (nuint)columnIndex,
                &result,
                &resultLength,
                cancellation.Flag,
                &error);
            ParquetSharpRustTelemetry.RecordFfiCall();
            try
            {
                CheckStatus(status, error, _decryption, _source, "Read Parquet column", cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (result == null)
                    throw new ParquetException("Native reader returned no column data.");
                if (resultLength > int.MaxValue)
                    throw new ParquetException("Parquet column snapshot exceeds the managed size limit.");
                var span = new ReadOnlySpan<byte>(result, (int)resultLength);
                return ColumnReader.CreateFromBinary(
                    span,
                    descriptor,
                    columnIndex,
                    logicalTypeFactory,
                    logicalReadConverterFactory,
                    fileReader,
                    rowGroupIndex,
                    columnChunkMetaDataFactory);
            }
            finally
            {
                Methods.psr_reader_buffer_free(result, resultLength);
            }
        }
        finally
        {
            if (addedRef)
                DangerousRelease();
        }
    }

    internal byte[] ReadVariant(int rowGroupIndex, int firstColumnIndex)
    {
        var addedRef = false;
        try
        {
            DangerousAddRef(ref addedRef);
            byte* result = null;
            nuint resultLength = 0;
            sbyte* error = null;
            var status = Methods.psr_reader_handle_variant(
                (void*)DangerousGetHandle(),
                (nuint)rowGroupIndex,
                null,
                0,
                firstColumnIndex,
                &result,
                &resultLength,
                &error);
            ParquetSharpRustTelemetry.RecordFfiCall();
            try
            {
                CheckStatus(status, error, _decryption, _source, "Read Parquet Variant");
                if (result == null)
                    throw new ParquetException("Native reader returned no Variant data.");
                if (resultLength > int.MaxValue)
                    throw new ParquetException("Parquet Variant snapshot exceeds the managed size limit.");
                var buffer = new byte[(int)resultLength];
                Marshal.Copy((IntPtr)result, buffer, 0, buffer.Length);
                return buffer;
            }
            finally
            {
                Methods.psr_reader_buffer_free(result, resultLength);
            }
        }
        finally
        {
            if (addedRef)
                DangerousRelease();
        }
    }

    internal byte[] ReadBloomFilter(int rowGroupIndex, int columnIndex)
    {
        var addedRef = false;
        try
        {
            DangerousAddRef(ref addedRef);
            byte* result = null;
            nuint resultLength = 0;
            sbyte* error = null;
            var status = Methods.psr_reader_handle_bloom_filter(
                (void*)DangerousGetHandle(),
                (nuint)rowGroupIndex,
                (nuint)columnIndex,
                &result,
                &resultLength,
                &error);
            ParquetSharpRustTelemetry.RecordFfiCall();
            try
            {
                CheckStatus(status, error, _decryption, _source, "Read Parquet Bloom filter");
                if (resultLength == 0 || result == null)
                    return Array.Empty<byte>();
                if (resultLength > int.MaxValue)
                    throw new ParquetException("Parquet Bloom filter bitset exceeds the managed size limit.");
                var buffer = new byte[(int)resultLength];
                Marshal.Copy((IntPtr)result, buffer, 0, buffer.Length);
                return buffer;
            }
            finally
            {
                Methods.psr_reader_buffer_free(result, resultLength);
            }
        }
        finally
        {
            if (addedRef)
                DangerousRelease();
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
        var addedRef = false;
        try
        {
            DangerousAddRef(ref addedRef);
            byte flag = 0;
            using var cancellation = new NativeCancellation(cancellationToken, &flag);
            Apache.Arrow.C.CArrowSchema cTargetSchema = default;
            Apache.Arrow.C.CArrowArray cOutArray = default;
            Apache.Arrow.C.CArrowSchema cOutSchema = default;
            try
            {
                void* targetSchemaPtr = null;
                if (targetSchema != null)
                {
                    Apache.Arrow.C.CArrowSchemaExporter.ExportSchema(targetSchema, &cTargetSchema);
                    targetSchemaPtr = &cTargetSchema;
                }

                fixed (nuint* leafPtr = leafIndices)
                {
                    sbyte* error = null;
                    var status = Methods.psr_reader_read_arrow_batch(
                        (void*)DangerousGetHandle(),
                        (nuint)rowGroupIndex,
                        (nuint)rowOffset,
                        (nuint)maxRows,
                        leafPtr,
                        (nuint)leafIndices.Length,
                        targetSchemaPtr,
                        &cOutArray,
                        &cOutSchema,
                        cancellation.Flag,
                        &error);
                    ParquetSharpRustTelemetry.RecordFfiCall();
                    CheckStatus(status, error, _decryption, _source, "Read Parquet Arrow batch", cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var importedSchema = Apache.Arrow.C.CArrowSchemaImporter.ImportSchema(&cOutSchema);
                return Apache.Arrow.C.CArrowArrayImporter.ImportRecordBatch(&cOutArray, importedSchema);
            }
            finally
            {
                Methods.psr_arrow_release(&cOutArray, &cOutSchema);
                Methods.psr_arrow_release(null, &cTargetSchema);
            }
        }
        finally
        {
            if (addedRef)
                DangerousRelease();
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        CleanupManagedResources();
    }

    protected override bool ReleaseHandle()
    {
        Methods.psr_reader_free((void*)handle);
        CleanupManagedResources();
        return true;
    }

    private void ConfigureHandle(bool pageChecksumVerification, out long footerSize)
    {
        if (pageChecksumVerification)
        {
            sbyte* error = null;
            var status = Methods.psr_reader_set_verify_checksums(
                (void*)handle,
                1,
                &error);
            CheckStatus(status, error, _decryption, _source, "Configure Parquet page checksum verification");
        }
        footerSize = Methods.psr_reader_footer_size((void*)handle);
    }

    private static JsonDocument ParseMetadata(byte* metadataPtr, nuint metadataLen)
    {
        if (metadataPtr == null)
            throw new ParquetException("Native reader returned no metadata data.");
        if (metadataLen > int.MaxValue)
            throw new ParquetException("Parquet metadata snapshot exceeds the managed size limit.");
        var buffer = new byte[(int)metadataLen];
        Marshal.Copy((IntPtr)metadataPtr, buffer, 0, buffer.Length);
        return JsonDocument.Parse(buffer);
    }

    private static void CheckStatus(
        int status,
        sbyte* error,
        EncryptionInterop? decryption,
        NativeRandomAccessSource? source,
        string operation,
        CancellationToken cancellationToken = default)
    {
        try
        {
            source?.ThrowIfFailed();
        }
        catch
        {
            Methods.psr_error_free(error);
            throw;
        }

        if (decryption != null)
        {
            decryption.Check(status, error, operation, cancellationToken);
        }
        else
        {
            NativeException.Check(status, error, operation, cancellationToken);
        }
    }

    private void CleanupManagedResources()
    {
        if (Interlocked.Exchange(ref _cleanedUp, 1) != 0)
            return;

        if (_memoryPressureAdded)
        {
            GC.RemoveMemoryPressure(_memoryPressureBytes);
            _memoryPressureAdded = false;
        }

        _decryption?.Dispose();
        _source?.Dispose();
        if (_tempFilePath != null)
        {
            try
            {
                if (File.Exists(_tempFilePath))
                {
                    File.Delete(_tempFilePath);
                }
            }
            catch
            {
                // Best-effort temporary spill cleanup.
            }
        }
    }

    private readonly NativeRandomAccessSource? _source;
    private readonly EncryptionInterop? _decryption;
    private readonly long _memoryPressureBytes;
    private readonly string? _tempFilePath;
    private bool _memoryPressureAdded;
    private int _cleanedUp;
}
