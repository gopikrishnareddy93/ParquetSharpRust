# ColumnEncryptionPropertiesBuilder

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ColumnEncryptionPropertiesBuilder` | Type declaration (class) | ✓ | ✓ |
| `ColumnEncryptionPropertiesBuilder` | `ColumnEncryptionPropertiesBuilder(ParquetSharp.Schema.ColumnPath columnPath)` | ✓ | ✓ |
| `ColumnEncryptionPropertiesBuilder` | `ColumnEncryptionPropertiesBuilder(string columnName)` | ✓ | ✓ |
| `ColumnEncryptionPropertiesBuilder` | `ParquetSharp.ColumnEncryptionProperties Build()` | ✓ | ✓ |
| `ColumnEncryptionPropertiesBuilder` | `void Dispose()` | ✓ | ✓ |
| `ColumnEncryptionPropertiesBuilder` | `ParquetSharp.ColumnEncryptionPropertiesBuilder KeyId(string keyId)` | ✓ | ✓ |
| `ColumnEncryptionPropertiesBuilder` | `ParquetSharp.ColumnEncryptionPropertiesBuilder KeyMetadata(string keyMetadata)` | ✓ | ✓ |
| `ColumnEncryptionPropertiesBuilder` | `ParquetSharp.ColumnEncryptionPropertiesBuilder Key(byte[] key)` | ✓ | ✓ |
