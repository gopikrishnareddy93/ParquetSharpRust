using System;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using ParquetSharpRust.Interop.Generated;

namespace ParquetSharpRust.Interop;

internal sealed unsafe class EncryptionInterop : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int KeyCallback(void* context, byte* metadata, nuint metadataLength,
        byte* key, nuint keyCapacity, nuint* keyLength);

    internal EncryptionInterop(FileEncryptionProperties? properties)
    {
        if (properties == null) return;
        var footerKey = properties.CopyFooterKey();
        var aadPrefix = properties.CopyAadPrefix();
        try
        {
            var sourceColumns = properties.Columns;
            var columnCount = sourceColumns.Length;
            var footerMetadataByteCount = EncryptionUtilities.Utf8.GetByteCount(properties.FooterKeyMetadata.AsSpan());
            var totalArenaBytes = checked(footerKey.Length + (aadPrefix?.Length ?? 0) + footerMetadataByteCount);
            for (var i = 0; i < columnCount; ++i)
            {
                var column = sourceColumns[i];
                var columnKey = column.Key;
                try
                {
                    totalArenaBytes = checked(totalArenaBytes
                        + EncryptionUtilities.Utf8.GetByteCount(column.ColumnPath.AsSpan())
                        + columnKey.Length
                        + EncryptionUtilities.Utf8.GetByteCount(column.KeyMetadata.AsSpan()));
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(columnKey);
                }
            }

            byte* arenaBasePtr = null;
            if (totalArenaBytes > 0)
            {
                _secretArena = new byte[totalArenaBytes];
                _arenaPin = GCHandle.Alloc(_secretArena, GCHandleType.Pinned);
                arenaBasePtr = (byte*)_arenaPin.AddrOfPinnedObject();
            }

            var offset = 0;
            var footerKeyPointer = CopyBytesToArena(arenaBasePtr, ref offset, footerKey);
            var aadPointer = CopyBytesToArena(arenaBasePtr, ref offset, aadPrefix);
            var footerMetadataPointer = WriteUtf8ToArena(arenaBasePtr, ref offset, properties.FooterKeyMetadata, footerMetadataByteCount);

            PsrColumnKey* columnsPointer = null;
            if (columnCount > 0)
            {
                var columns = new PsrColumnKey[columnCount];
                _columnsPin = GCHandle.Alloc(columns, GCHandleType.Pinned);
                columnsPointer = (PsrColumnKey*)_columnsPin.AddrOfPinnedObject();
                for (var i = 0; i < columnCount; ++i)
                {
                    var column = sourceColumns[i];
                    var columnKey = column.Key;
                    try
                    {
                        var pathByteCount = EncryptionUtilities.Utf8.GetByteCount(column.ColumnPath.AsSpan());
                        var metadataByteCount = EncryptionUtilities.Utf8.GetByteCount(column.KeyMetadata.AsSpan());
                        var pathPointer = WriteUtf8ToArena(arenaBasePtr, ref offset, column.ColumnPath, pathByteCount);
                        var keyPointer = CopyBytesToArena(arenaBasePtr, ref offset, columnKey);
                        var metadataPointer = WriteUtf8ToArena(arenaBasePtr, ref offset, column.KeyMetadata, metadataByteCount);
                        columns[i] = new PsrColumnKey
                        {
                            path = pathPointer,
                            path_length = (nuint)pathByteCount,
                            key = keyPointer,
                            key_length = (nuint)columnKey.Length,
                            metadata = metadataPointer,
                            metadata_length = (nuint)metadataByteCount
                        };
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(columnKey);
                    }
                }
            }

            Encryption = new PsrEncryptionOptions
            {
                footer_key = footerKeyPointer,
                footer_key_length = (nuint)footerKey.Length,
                aad_prefix = aadPointer,
                aad_prefix_length = (nuint)(aadPrefix?.Length ?? 0),
                plaintext_footer = properties.EncryptedFooter ? (byte)0 : (byte)1,
                store_aad_prefix = properties.StoreAadPrefix ? (byte)1 : (byte)0,
                footer_key_metadata = footerMetadataPointer,
                footer_key_metadata_length = (nuint)footerMetadataByteCount,
                columns = columnsPointer,
                column_count = (nuint)columnCount
            };
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(footerKey);
            if (aadPrefix != null) CryptographicOperations.ZeroMemory(aadPrefix);
        }
    }

    internal EncryptionInterop(FileDecryptionProperties? properties)
    {
        if (properties == null) return;
        var footerKey = properties.CopyFooterKey();
        var aadPrefix = properties.CopyAadPrefix();
        try
        {
            var sourceColumns = properties.Columns;
            var columnCount = sourceColumns.Length;
            var totalArenaBytes = checked((footerKey?.Length ?? 0) + (aadPrefix?.Length ?? 0));
            for (var i = 0; i < columnCount; ++i)
            {
                var column = sourceColumns[i];
                var columnKey = column.Key;
                try
                {
                    totalArenaBytes = checked(totalArenaBytes
                        + EncryptionUtilities.Utf8.GetByteCount(column.ColumnPath.AsSpan())
                        + columnKey.Length);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(columnKey);
                }
            }

            byte* arenaBasePtr = null;
            if (totalArenaBytes > 0)
            {
                _secretArena = new byte[totalArenaBytes];
                _arenaPin = GCHandle.Alloc(_secretArena, GCHandleType.Pinned);
                arenaBasePtr = (byte*)_arenaPin.AddrOfPinnedObject();
            }

            var offset = 0;
            var footerKeyPointer = CopyBytesToArena(arenaBasePtr, ref offset, footerKey);
            var aadPointer = CopyBytesToArena(arenaBasePtr, ref offset, aadPrefix);

            PsrColumnKey* columnsPointer = null;
            if (columnCount > 0)
            {
                var columns = new PsrColumnKey[columnCount];
                _columnsPin = GCHandle.Alloc(columns, GCHandleType.Pinned);
                columnsPointer = (PsrColumnKey*)_columnsPin.AddrOfPinnedObject();
                for (var i = 0; i < columnCount; ++i)
                {
                    var column = sourceColumns[i];
                    var columnKey = column.Key;
                    try
                    {
                        var pathByteCount = EncryptionUtilities.Utf8.GetByteCount(column.ColumnPath.AsSpan());
                        var pathPointer = WriteUtf8ToArena(arenaBasePtr, ref offset, column.ColumnPath, pathByteCount);
                        var keyPointer = CopyBytesToArena(arenaBasePtr, ref offset, columnKey);
                        columns[i] = new PsrColumnKey
                        {
                            path = pathPointer,
                            path_length = (nuint)pathByteCount,
                            key = keyPointer,
                            key_length = (nuint)columnKey.Length,
                            metadata = null,
                            metadata_length = 0
                        };
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(columnKey);
                    }
                }
            }

            _retriever = properties.KeyRetriever;
            if (_retriever != null) _callback = RetrieveKey;
            Decryption = new PsrDecryptionOptions
            {
                footer_key = footerKeyPointer,
                footer_key_length = (nuint)(footerKey?.Length ?? 0),
                aad_prefix = aadPointer,
                aad_prefix_length = (nuint)(aadPrefix?.Length ?? 0),
                columns = columnsPointer,
                column_count = (nuint)columnCount,
                key_retriever = _callback == null ? null :
                    (delegate* unmanaged[Cdecl]<void*, byte*, nuint, byte*, nuint, nuint*, int>)
                    Marshal.GetFunctionPointerForDelegate(_callback),
                check_footer_integrity = properties.CheckPlaintextFooterIntegrity ? (byte)1 : (byte)0
            };
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            if (footerKey != null) CryptographicOperations.ZeroMemory(footerKey);
            if (aadPrefix != null) CryptographicOperations.ZeroMemory(aadPrefix);
        }
    }

    internal PsrEncryptionOptions Encryption { get; }
    internal PsrDecryptionOptions Decryption { get; }

    internal void Check(int status, sbyte* error, string operation, CancellationToken cancellationToken = default)
    {
        if (_failure != null)
        {
            var failure = _failure;
            _failure = null;
            Methods.psr_error_free(error);
            failure.Throw();
        }
        NativeException.Check(status, error, operation, cancellationToken);
    }

    private byte* CopyBytesToArena(byte* arenaBasePtr, ref int offset, byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        bytes.AsSpan().CopyTo(_secretArena.AsSpan(offset, bytes.Length));
        var pointer = arenaBasePtr + offset;
        offset += bytes.Length;
        return pointer;
    }

    private byte* WriteUtf8ToArena(byte* arenaBasePtr, ref int offset, string text, int byteCount)
    {
        if (byteCount == 0) return null;
        EncryptionUtilities.Utf8.GetBytes(text.AsSpan(), _secretArena.AsSpan(offset, byteCount));
        var pointer = arenaBasePtr + offset;
        offset += byteCount;
        return pointer;
    }

    private int RetrieveKey(void* context, byte* metadata, nuint metadataLength,
        byte* key, nuint keyCapacity, nuint* keyLength)
    {
        *keyLength = 0;
        if (_failure != null) return -1;
        try
        {
            var text = EncryptionUtilities.Utf8.GetString(new ReadOnlySpan<byte>(metadata, checked((int)metadataLength)));
            var retrieved = _retriever!.GetKey(text);
            byte[] copy;
            try { copy = EncryptionUtilities.CopyKey(retrieved); }
            finally
            {
                if (_retriever.ReturnsOwnedKeys) EncryptionUtilities.Clear(retrieved);
            }
            try
            {
                if ((nuint)copy.Length > keyCapacity) throw new InvalidOperationException("Native key buffer is too small.");
                copy.AsSpan().CopyTo(new Span<byte>(key, checked((int)keyCapacity)));
                *keyLength = (nuint)copy.Length;
            }
            finally
            {
                EncryptionUtilities.Clear(copy);
            }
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
        if (_secretArena != null)
        {
            CryptographicOperations.ZeroMemory(_secretArena);
            _secretArena = null;
        }
        if (_arenaPin.IsAllocated)
        {
            _arenaPin.Free();
        }
        if (_columnsPin.IsAllocated)
        {
            _columnsPin.Free();
        }
        GC.KeepAlive(_callback);
    }

    private byte[]? _secretArena;
    private GCHandle _arenaPin;
    private GCHandle _columnsPin;
    private readonly DecryptionKeyRetriever? _retriever;
    private readonly KeyCallback? _callback;
    private ExceptionDispatchInfo? _failure;
}
