# Encryption.ReadonlyKmsConnectionConfig

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Encryption.ReadonlyKmsConnectionConfig` | Type declaration (class) | ✓ | ✓ |
| `Encryption.ReadonlyKmsConnectionConfig` | `property IReadOnlyDictionary<string, string> CustomKmsConf { get; }` | ✓ | ✓ |
| `Encryption.ReadonlyKmsConnectionConfig` | `property string KeyAccessToken { get; }` | ✓ | ✓ |
| `Encryption.ReadonlyKmsConnectionConfig` | `property string KmsInstanceId { get; }` | ✓ | ✓ |
| `Encryption.ReadonlyKmsConnectionConfig` | `property string KmsInstanceUrl { get; }` | ✓ | ✓ |

An immutable, deep-copied snapshot passed to `KmsClientFactory`; it remains
valid after the originating mutable configuration is changed or disposed.
