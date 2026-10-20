using System;
using System.Security.Cryptography;

namespace ParquetSharpRust;

public sealed class FileDecryptionProperties : IDisposable
{
    internal FileDecryptionProperties(byte[]? footerKey, byte[]? aadPrefix, ColumnDecryptionProperties[] columns,
        DecryptionKeyRetriever? keyRetriever, bool checkFooterIntegrity)
    {
        _columns = EncryptionUtilities.CloneColumns(columns, column => column.ColumnPath, column => column.DeepClone());
        _footerKey = footerKey == null ? null : (byte[])footerKey.Clone();
        _aadPrefix = aadPrefix == null ? null : (byte[])aadPrefix.Clone();
        KeyRetriever = keyRetriever;
        CheckPlaintextFooterIntegrity = checkFooterIntegrity;
    }

    public byte[] FooterKey
    {
        get
        {
            ThrowIfDisposed();
            return _footerKey == null ? Array.Empty<byte>() : (byte[])_footerKey.Clone();
        }
    }

    public string AadPrefix
    {
        get
        {
            ThrowIfDisposed();
            return _aadPrefix == null ? string.Empty : System.Text.Encoding.UTF8.GetString(_aadPrefix);
        }
    }

    public FileDecryptionProperties DeepClone()
    {
        ThrowIfDisposed();
        return new FileDecryptionProperties(_footerKey, _aadPrefix, _columns, KeyRetriever?.CloneForFile(), CheckPlaintextFooterIntegrity);
    }

    public bool CheckPlaintextFooterIntegrity { get; }
    public DecryptionKeyRetriever? KeyRetriever { get; }
    public AadPrefixVerifier AadPrefixVerifier => throw new NotImplementedException();
    public bool PlaintextFilesAllowed => throw new NotImplementedException();

    internal ColumnDecryptionProperties[] Columns
    {
        get { ThrowIfDisposed(); return _columns; }
    }

    public byte[] ColumnKey(string columPath)
    {
        ThrowIfDisposed();
        EncryptionUtilities.ValidatePath(columPath);
        foreach (var column in _columns)
            if (column.ColumnPath == columPath) return column.Key;
        return Array.Empty<byte>();
    }

    internal byte[]? CopyFooterKey()
    {
        ThrowIfDisposed();
        return _footerKey == null ? null : (byte[])_footerKey.Clone();
    }

    internal byte[]? CopyAadPrefix()
    {
        ThrowIfDisposed();
        return _aadPrefix == null ? null : (byte[])_aadPrefix.Clone();
    }

    public void Dispose()
    {
        if (_disposed) return;
        EncryptionUtilities.Clear(_footerKey);
        if (_aadPrefix != null) CryptographicOperations.ZeroMemory(_aadPrefix);
        foreach (var column in _columns) column.Dispose();
        _disposed = true;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(FileDecryptionProperties));
    }

    private readonly byte[]? _footerKey;
    private readonly byte[]? _aadPrefix;
    private readonly ColumnDecryptionProperties[] _columns;
    private bool _disposed;
}
