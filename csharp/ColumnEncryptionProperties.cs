using System;

namespace ParquetSharpRust;

public sealed class ColumnEncryptionProperties : IDisposable
{
    internal ColumnEncryptionProperties(string path, byte[]? key, string metadata, bool encrypted = true)
    {
        ColumnPath = path;
        _key = key == null ? null : EncryptionUtilities.CopyKey(key);
        KeyMetadata = metadata;
        IsEncrypted = encrypted;
    }

    public string ColumnPath { get; }
    public bool IsEncrypted { get; }
    public bool IsEncryptedWithFooterKey => IsEncrypted && _key == null;
    public string KeyMetadata { get; }
    public byte[] Key
    {
        get
        {
            ThrowIfDisposed();
            return _key == null ? Array.Empty<byte>() : (byte[])_key.Clone();
        }
    }

    public ColumnEncryptionProperties DeepClone()
    {
        ThrowIfDisposed();
        return new ColumnEncryptionProperties(ColumnPath, _key, KeyMetadata, IsEncrypted);
    }

    public void Dispose()
    {
        if (_disposed) return;
        EncryptionUtilities.Clear(_key);
        _disposed = true;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnEncryptionProperties));
    }

    private readonly byte[]? _key;
    private bool _disposed;
}
