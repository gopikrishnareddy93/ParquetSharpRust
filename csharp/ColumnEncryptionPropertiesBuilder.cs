using System;
using ParquetSharpRust.Schema;

namespace ParquetSharpRust;

public sealed class ColumnEncryptionPropertiesBuilder : IDisposable
{
    public ColumnEncryptionPropertiesBuilder(string columnName)
    {
        _path = EncryptionUtilities.ValidatePath(columnName);
    }

    public ColumnEncryptionPropertiesBuilder(ColumnPath columnPath)
        : this(columnPath?.ToDotString() ?? throw new ArgumentNullException(nameof(columnPath))) { }

    public ColumnEncryptionPropertiesBuilder Key(byte[] key)
    {
        ThrowIfDisposed();
        var copy = EncryptionUtilities.CopyKey(key);
        EncryptionUtilities.Clear(_key);
        _key = copy;
        return this;
    }

    public ColumnEncryptionPropertiesBuilder KeyMetadata(string keyMetadata)
    {
        ThrowIfDisposed();
        _metadata = EncryptionUtilities.ValidateMetadata(keyMetadata);
        return this;
    }

    public ColumnEncryptionPropertiesBuilder KeyId(string keyId) => KeyMetadata(keyId);

    public ColumnEncryptionProperties Build()
    {
        ThrowIfDisposed();
        if (_key == null && _metadata.Length != 0)
            throw new InvalidOperationException("Column key metadata requires an explicit column key.");
        return new ColumnEncryptionProperties(_path, _key, _metadata);
    }

    public void Dispose()
    {
        if (_disposed) return;
        EncryptionUtilities.Clear(_key);
        _disposed = true;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnEncryptionPropertiesBuilder));
    }

    private readonly string _path;
    private byte[]? _key;
    private string _metadata = string.Empty;
    private bool _disposed;
}
