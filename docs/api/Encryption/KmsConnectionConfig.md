# Encryption.KmsConnectionConfig

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Encryption.KmsConnectionConfig` | Type declaration (class) | ✓ | ✓ |
| `Encryption.KmsConnectionConfig` | `KmsConnectionConfig()` | ✓ | ✓ |
| `Encryption.KmsConnectionConfig` | `void Dispose()` | ✓ | ✓ |
| `Encryption.KmsConnectionConfig` | `void RefreshKeyAccessToken(string newToken)` | ✓ | ✓ |
| `Encryption.KmsConnectionConfig` | `property IReadOnlyDictionary<string, string> CustomKmsConf { get; set; }` | ✓ | ✓ |
| `Encryption.KmsConnectionConfig` | `property string KeyAccessToken { get; set; }` | ✓ | ✓ |
| `Encryption.KmsConnectionConfig` | `property string KmsInstanceId { get; set; }` | ✓ | ✓ |
| `Encryption.KmsConnectionConfig` | `property string KmsInstanceUrl { get; set; }` | ✓ | ✓ |

Defaults: empty instance ID/URL, access token `DEFAULT`, empty custom settings.
Strings require valid UTF-8 and custom settings are defensively copied.
The factory snapshots instance/custom settings. Like Arrow, decryption
properties share a refreshable access token with their originating connection;
token refresh affects their subsequent KMS lookups and partitions cached keys
away from the old token. Callback configurations themselves are immutable
snapshots of the token at the time the client is created. Encryption
fills missing ID/URL with `DEFAULT`; decryption resolves missing values from
footer material separately for each file. Explicit connection values override
footer values. Disposed configuration access throws.
