# ColumnEncryptionProperties

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ColumnEncryptionProperties` | Type declaration (class) | ✓ | ✓ |
| `ColumnEncryptionProperties` | `ParquetSharp.ColumnEncryptionProperties DeepClone()` | ✓ | ✓ |
| `ColumnEncryptionProperties` | `void Dispose()` | ✓ | ✓ |
| `ColumnEncryptionProperties` | `property string ColumnPath { get; }` | ✓ | ✓ |
| `ColumnEncryptionProperties` | `property bool IsEncrypted { get; }` | ✓ | ✓ |
| `ColumnEncryptionProperties` | `property bool IsEncryptedWithFooterKey { get; }` | ✓ | ✓ |
| `ColumnEncryptionProperties` | `property byte[] Key { get; }` | ✓ | ✓ |
| `ColumnEncryptionProperties` | `property string KeyMetadata { get; }` | ✓ | ✓ |
