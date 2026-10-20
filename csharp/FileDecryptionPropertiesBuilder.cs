using System;
using System.Security.Cryptography;

namespace ParquetSharpRust;

public sealed class FileDecryptionPropertiesBuilder : IDisposable
{
    public FileDecryptionPropertiesBuilder() { }

    public FileDecryptionPropertiesBuilder FooterKey(byte[] footerKey)
    {
        ThrowIfDisposed();
        if (footerKey == null) throw new ArgumentNullException(nameof(footerKey));
        ReplaceKey(EncryptionUtilities.CopyKey(footerKey));
        return this;
    }

    public FileDecryptionPropertiesBuilder AadPrefix(string aadPrefix)
    {
        ThrowIfDisposed();
        if (aadPrefix == null) throw new ArgumentNullException(nameof(aadPrefix));
        var value = EncryptionUtilities.Utf8.GetBytes(aadPrefix);
        if (_aadPrefix != null) CryptographicOperations.ZeroMemory(_aadPrefix);
        _aadPrefix = value;
        return this;
    }

    public FileDecryptionProperties Build()
    {
        ThrowIfDisposed();
        if (_footerKey == null && _keyRetriever == null)
            throw new InvalidOperationException("A footer key or key retriever is required for decryption.");
        if (_keyRetriever != null && (_footerKey != null || _columns.Length != 0))
            throw new InvalidOperationException("Key retrievers cannot be combined with explicit footer or column keys.");
        return new FileDecryptionProperties(_footerKey, _aadPrefix, _columns, _keyRetriever, _checkFooterIntegrity);
    }

    public FileDecryptionPropertiesBuilder ColumnKeys(ColumnDecryptionProperties[] columnDecryptionProperties)
    {
        ThrowIfDisposed();
        var copy = EncryptionUtilities.CloneColumns(columnDecryptionProperties, column => column.ColumnPath, column => column.DeepClone());
        foreach (var column in _columns) column.Dispose();
        _columns = copy;
        return this;
    }

    public FileDecryptionPropertiesBuilder KeyRetriever(DecryptionKeyRetriever keyRetriever)
    {
        ThrowIfDisposed();
        _keyRetriever = keyRetriever ?? throw new ArgumentNullException(nameof(keyRetriever));
        return this;
    }

    public FileDecryptionPropertiesBuilder DisableFooterSignatureVerification()
    {
        ThrowIfDisposed();
        _checkFooterIntegrity = false;
        return this;
    }

    public FileDecryptionPropertiesBuilder AadPrefixVerifier(AadPrefixVerifier aadPrefixVerifier) =>
        throw new NotImplementedException();

    public FileDecryptionPropertiesBuilder PlaintextFilesAllowed() =>
        throw new NotImplementedException();

    public void Dispose()
    {
        if (_disposed) return;
        if (_footerKey != null) CryptographicOperations.ZeroMemory(_footerKey);
        if (_aadPrefix != null) CryptographicOperations.ZeroMemory(_aadPrefix);
        foreach (var column in _columns) column.Dispose();
        _disposed = true;
    }

    private void ReplaceKey(byte[] key)
    {
        if (_footerKey != null) CryptographicOperations.ZeroMemory(_footerKey);
        _footerKey = key;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(FileDecryptionPropertiesBuilder));
    }

    private byte[]? _footerKey;
    private byte[]? _aadPrefix;
    private ColumnDecryptionProperties[] _columns = Array.Empty<ColumnDecryptionProperties>();
    private DecryptionKeyRetriever? _keyRetriever;
    private bool _checkFooterIntegrity = true;
    private bool _disposed;
}
