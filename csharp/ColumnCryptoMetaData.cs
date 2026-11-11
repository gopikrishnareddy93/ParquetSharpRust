using System;

namespace ParquetSharpRust;

public sealed class ColumnCryptoMetaData : System.IDisposable
{
    internal ColumnCryptoMetaData() { }

    public Schema.ColumnPath ColumnPath { get; internal init; } = new Schema.ColumnPath(Array.Empty<string>());
    public bool EncryptedWithFooterKey { get; internal init; }
    public string KeyMetadata { get; internal init; } = string.Empty;
    public void Dispose() { }
}
