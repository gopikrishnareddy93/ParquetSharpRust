# FileEncryptionPropertiesBuilder

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `FileEncryptionPropertiesBuilder` | Type declaration (class) | ✓ | ✓ |
| `FileEncryptionPropertiesBuilder` | `FileEncryptionPropertiesBuilder(byte[] footerKey)` | ✓ | ✓ |
| `FileEncryptionPropertiesBuilder` | `ParquetSharp.FileEncryptionPropertiesBuilder AadPrefix(string aadPrefix)` | ✓ | ✓ |
| `FileEncryptionPropertiesBuilder` | `ParquetSharp.FileEncryptionPropertiesBuilder Algorithm(ParquetSharp.ParquetCipher parquetCipher)` | ✓ | ✓ |
| `FileEncryptionPropertiesBuilder` | `ParquetSharp.FileEncryptionProperties Build()` | ✓ | ✓ |
| `FileEncryptionPropertiesBuilder` | `ParquetSharp.FileEncryptionPropertiesBuilder DisableAadPrefixStorage()` | ✓ | ✓ |
| `FileEncryptionPropertiesBuilder` | `void Dispose()` | ✓ | ✓ |
| `FileEncryptionPropertiesBuilder` | `ParquetSharp.FileEncryptionPropertiesBuilder EncryptedColumns(ParquetSharp.ColumnEncryptionProperties[] columnEncryptionProperties)` | ✓ | ✓ |
| `FileEncryptionPropertiesBuilder` | `ParquetSharp.FileEncryptionPropertiesBuilder FooterKeyId(string footerKeyId)` | ✓ | ✓ |
| `FileEncryptionPropertiesBuilder` | `ParquetSharp.FileEncryptionPropertiesBuilder FooterKeyMetadata(string footerKeyMetadata)` | ✓ | ✓ |
| `FileEncryptionPropertiesBuilder` | `ParquetSharp.FileEncryptionPropertiesBuilder SetPlaintextFooter()` | ✓ | ✓ |
