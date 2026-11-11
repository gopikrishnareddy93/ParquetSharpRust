# FileEncryptionProperties

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `FileEncryptionProperties` | Type declaration (class) | ✓ | ✓ |
| `FileEncryptionProperties` | `ParquetSharp.ColumnEncryptionProperties ColumnEncryptionProperties(string columnPath)` | ✓ | ✓ |
| `FileEncryptionProperties` | `ParquetSharp.FileEncryptionProperties DeepClone()` | ✓ | ✓ |
| `FileEncryptionProperties` | `void Dispose()` | ✓ | ✓ |
| `FileEncryptionProperties` | `property bool EncryptedFooter { get; }` | ✓ | ✓ |
| `FileEncryptionProperties` | `property string FileAad { get; }` | ✓ | ✗ |
| `FileEncryptionProperties` | `property byte[] FooterKey { get; }` | ✓ | ✓ |
| `FileEncryptionProperties` | `property string FooterKeyMetadata { get; }` | ✓ | ✓ |

The backend creates fresh random file-unique AAD in each writer's
`FileEncryptor`, not in `FileEncryptionProperties`; the current writer FFI does
not expose that per-file encryptor snapshot.
