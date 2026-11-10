using System;

namespace ParquetSharpRust;

public sealed class ColumnDecryptionProperties : IDisposable
{
    internal ColumnDecryptionProperties(string path, byte[] key)
    {
        ColumnPath = path;
        _key = EncryptionUtilities.CopyKey(key);
    }

    public string ColumnPath { get; }
    public byte[] Key
    {
        get
        {
            ThrowIfDisposed();
            return (byte[])_key.Clone();
        }
    }

    public ColumnDecryptionProperties DeepClone()
    {
        ThrowIfDisposed();
        return new ColumnDecryptionProperties(ColumnPath, _key);
    }

    public void Dispose()
    {
        if (_disposed) return;
        EncryptionUtilities.Clear(_key);
        _disposed = true;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnDecryptionProperties));
    }

    private readonly byte[] _key;
    private bool _disposed;
}
