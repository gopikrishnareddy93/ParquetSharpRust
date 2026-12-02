using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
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
        try
        {
            var key = properties.CopyFooterKey();
            var keyPointer = Pin(key, sensitive: true);
            var aad = properties.CopyAadPrefix();
            var aadPointer = Pin(aad, sensitive: true);
            var metadata = EncryptionUtilities.Utf8.GetBytes(properties.FooterKeyMetadata);
            var columns = new PsrColumnKey[properties.Columns.Length];
            for (var i = 0; i < columns.Length; ++i)
            {
                var column = properties.Columns[i];
                columns[i] = Column(column.ColumnPath, column.Key, column.KeyMetadata);
            }
            Encryption = new PsrEncryptionOptions
            {
                footer_key = keyPointer,
                footer_key_length = (nuint)key.Length,
                aad_prefix = aadPointer,
                aad_prefix_length = (nuint)(aad?.Length ?? 0),
                plaintext_footer = properties.EncryptedFooter ? (byte)0 : (byte)1,
                store_aad_prefix = properties.StoreAadPrefix ? (byte)1 : (byte)0,
                footer_key_metadata = Pin(metadata),
                footer_key_metadata_length = (nuint)metadata.Length,
                columns = (PsrColumnKey*)PinArray(columns),
                column_count = (nuint)columns.Length
            };
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal EncryptionInterop(FileDecryptionProperties? properties)
    {
        if (properties == null) return;
        try
        {
            var key = properties.CopyFooterKey();
            var keyPointer = Pin(key, sensitive: true);
            var aad = properties.CopyAadPrefix();
            var aadPointer = Pin(aad, sensitive: true);
            var columns = new PsrColumnKey[properties.Columns.Length];
            for (var i = 0; i < columns.Length; ++i)
            {
                var column = properties.Columns[i];
                columns[i] = Column(column.ColumnPath, column.Key, string.Empty);
            }
            _retriever = properties.KeyRetriever;
            if (_retriever != null) _callback = RetrieveKey;
            Decryption = new PsrDecryptionOptions
            {
                footer_key = keyPointer,
                footer_key_length = (nuint)(key?.Length ?? 0),
                aad_prefix = aadPointer,
                aad_prefix_length = (nuint)(aad?.Length ?? 0),
                columns = (PsrColumnKey*)PinArray(columns),
                column_count = (nuint)columns.Length,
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
    }

    internal PsrEncryptionOptions Encryption { get; }
    internal PsrDecryptionOptions Decryption { get; }

    internal void Check(int status, sbyte* error, string operation)
    {
        if (_failure != null)
        {
            var failure = _failure;
            _failure = null;
            Methods.psr_error_free(error);
            failure.Throw();
        }
        NativeException.Check(status, error, operation);
    }

    private PsrColumnKey Column(string path, byte[] key, string metadata)
    {
        var keyPointer = Pin(key, sensitive: true);
        var pathBytes = EncryptionUtilities.Utf8.GetBytes(path);
        var metadataBytes = EncryptionUtilities.Utf8.GetBytes(metadata);
        return new PsrColumnKey
        {
            path = Pin(pathBytes),
            path_length = (nuint)pathBytes.Length,
            key = keyPointer,
            key_length = (nuint)key.Length,
            metadata = Pin(metadataBytes),
            metadata_length = (nuint)metadataBytes.Length
        };
    }

    private byte* Pin(byte[]? bytes, bool sensitive = false)
    {
        if (bytes == null) return null;
        if (sensitive) _secrets.Add(bytes);
        return (byte*)PinArray(bytes);
    }

    private void* PinArray(Array array)
    {
        if (array.Length == 0) return null;
        var pin = GCHandle.Alloc(array, GCHandleType.Pinned);
        _pins.Add(pin);
        return (void*)pin.AddrOfPinnedObject();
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
        foreach (var secret in _secrets) EncryptionUtilities.Clear(secret);
        _secrets.Clear();
        foreach (var pin in _pins) pin.Free();
        _pins.Clear();
        GC.KeepAlive(_callback);
    }

    private readonly List<GCHandle> _pins = new();
    private readonly List<byte[]> _secrets = new();
    private readonly DecryptionKeyRetriever? _retriever;
    private readonly KeyCallback? _callback;
    private ExceptionDispatchInfo? _failure;
}
