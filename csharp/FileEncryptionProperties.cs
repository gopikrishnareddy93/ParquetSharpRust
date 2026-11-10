using System;
using System.Security.Cryptography;

namespace ParquetSharpRust;

public sealed class FileEncryptionProperties : IDisposable
{
    internal FileEncryptionProperties(byte[] footerKey, byte[]? aadPrefix, bool encryptedFooter, bool storeAadPrefix,
        ColumnEncryptionProperties[] columns, string footerKeyMetadata)
    {
        _columns = EncryptionUtilities.CloneColumns(columns, column => column.ColumnPath, column => column.DeepClone());
        _footerKey = (byte[])footerKey.Clone();
        _aadPrefix = aadPrefix == null ? null : (byte[])aadPrefix.Clone();
        EncryptedFooter = encryptedFooter;
        StoreAadPrefix = storeAadPrefix;
        FooterKeyMetadata = footerKeyMetadata;
    }

    public bool EncryptedFooter { get; }
    public string FileAad => throw new NotImplementedException();

    public byte[] FooterKey
    {
        get
        {
            ThrowIfDisposed();
            return (byte[])_footerKey.Clone();
        }
    }
    internal bool StoreAadPrefix { get; }
    public string FooterKeyMetadata { get; }
    internal ColumnEncryptionProperties[] Columns
    {
        get { ThrowIfDisposed(); return _columns; }
    }

    public ColumnEncryptionProperties ColumnEncryptionProperties(string columnPath)
    {
        ThrowIfDisposed();
        EncryptionUtilities.ValidatePath(columnPath);
        foreach (var column in _columns)
            if (column.ColumnPath == columnPath) return column.DeepClone();
        return new ColumnEncryptionProperties(columnPath, null, string.Empty, _columns.Length == 0);
    }

    internal byte[] CopyFooterKey()
    {
        ThrowIfDisposed();
        return (byte[])_footerKey.Clone();
    }

    internal byte[]? CopyAadPrefix()
    {
        ThrowIfDisposed();
        return _aadPrefix == null ? null : (byte[])_aadPrefix.Clone();
    }

    public FileEncryptionProperties DeepClone()
    {
        ThrowIfDisposed();
        return new FileEncryptionProperties(_footerKey, _aadPrefix, EncryptedFooter, StoreAadPrefix, _columns, FooterKeyMetadata);
    }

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
        if (_disposed) throw new ObjectDisposedException(nameof(FileEncryptionProperties));
    }

    private readonly byte[] _footerKey;
    private readonly byte[]? _aadPrefix;
    private readonly ColumnEncryptionProperties[] _columns;
    private bool _disposed;
}
