using System;
using ParquetSharpRust.Schema;

namespace ParquetSharpRust;

public sealed class ColumnDecryptionPropertiesBuilder : IDisposable
{
    public ColumnDecryptionPropertiesBuilder(string columnName)
    {
        _path = EncryptionUtilities.ValidatePath(columnName);
    }

    public ColumnDecryptionPropertiesBuilder(ColumnPath columnPath)
        : this(columnPath?.ToDotString() ?? throw new ArgumentNullException(nameof(columnPath))) { }

    public ColumnDecryptionPropertiesBuilder Key(byte[] key)
    {
        ThrowIfDisposed();
        var copy = EncryptionUtilities.CopyKey(key);
        EncryptionUtilities.Clear(_key);
        _key = copy;
        return this;
    }

    public ColumnDecryptionProperties Build()
    {
        ThrowIfDisposed();
        if (_key == null) throw new InvalidOperationException("A column decryption key is required.");
        return new ColumnDecryptionProperties(_path, _key);
    }

    public void Dispose()
    {
        if (_disposed) return;
        EncryptionUtilities.Clear(_key);
        _disposed = true;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnDecryptionPropertiesBuilder));
    }

    private readonly string _path;
    private byte[]? _key;
    private bool _disposed;
}
