using System;
using System.Security.Cryptography;

namespace ParquetSharpRust;

public sealed class FileEncryptionPropertiesBuilder : IDisposable
{
    public FileEncryptionPropertiesBuilder(byte[] footerKey)
    {
        if (footerKey == null) throw new ArgumentNullException(nameof(footerKey));
        _footerKey = EncryptionUtilities.CopyKey(footerKey);
    }

    public FileEncryptionPropertiesBuilder AadPrefix(string aadPrefix)
    {
        ThrowIfDisposed();
        if (aadPrefix == null) throw new ArgumentNullException(nameof(aadPrefix));
        var value = EncryptionUtilities.Utf8.GetBytes(aadPrefix);
        if (_aadPrefix != null) CryptographicOperations.ZeroMemory(_aadPrefix);
        _aadPrefix = value;
        return this;
    }

    public FileEncryptionPropertiesBuilder Algorithm(ParquetCipher parquetCipher)
    {
        ThrowIfDisposed();
        if (parquetCipher != ParquetCipher.AesGcmV1)
            throw new NotSupportedException("Only AES-GCM V1 encryption is supported.");
        return this;
    }

    public FileEncryptionPropertiesBuilder DisableAadPrefixStorage()
    {
        ThrowIfDisposed();
        _storeAadPrefix = false;
        return this;
    }

    public FileEncryptionPropertiesBuilder SetPlaintextFooter()
    {
        ThrowIfDisposed();
        _encryptedFooter = false;
        return this;
    }

    public FileEncryptionProperties Build()
    {
        ThrowIfDisposed();
        return new FileEncryptionProperties(_footerKey, _aadPrefix, _encryptedFooter, _storeAadPrefix, _columns, _footerKeyMetadata);
    }

    public FileEncryptionPropertiesBuilder EncryptedColumns(ColumnEncryptionProperties[] columnEncryptionProperties)
    {
        ThrowIfDisposed();
        if (columnEncryptionProperties == null) throw new ArgumentNullException(nameof(columnEncryptionProperties));
        if (columnEncryptionProperties.Length == 0)
            throw new ArgumentException("An explicit encrypted column selection must not be empty.", nameof(columnEncryptionProperties));
        foreach (var column in columnEncryptionProperties)
            if (column != null && column.IsEncryptedWithFooterKey)
                throw new NotSupportedException("Selective encryption requires an explicit key for each selected column.");
        var copy = EncryptionUtilities.CloneColumns(columnEncryptionProperties, column => column.ColumnPath, column => column.DeepClone());
        foreach (var column in _columns) column.Dispose();
        _columns = copy;
        return this;
    }

    public FileEncryptionPropertiesBuilder FooterKeyMetadata(string footerKeyMetadata)
    {
        ThrowIfDisposed();
        _footerKeyMetadata = EncryptionUtilities.ValidateMetadata(footerKeyMetadata);
        return this;
    }

    public FileEncryptionPropertiesBuilder FooterKeyId(string footerKeyId) => FooterKeyMetadata(footerKeyId);

    public void Dispose()
    {
        if (_disposed) return;
        CryptographicOperations.ZeroMemory(_footerKey);
        if (_aadPrefix != null) CryptographicOperations.ZeroMemory(_aadPrefix);
        foreach (var column in _columns) column.Dispose();
        _disposed = true;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(FileEncryptionPropertiesBuilder));
    }

    private readonly byte[] _footerKey;
    private byte[]? _aadPrefix;
    private bool _encryptedFooter = true;
    private bool _storeAadPrefix = true;
    private ColumnEncryptionProperties[] _columns = Array.Empty<ColumnEncryptionProperties>();
    private string _footerKeyMetadata = string.Empty;
    private bool _disposed;
}
