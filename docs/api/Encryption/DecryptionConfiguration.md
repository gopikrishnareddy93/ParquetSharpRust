# Encryption.DecryptionConfiguration

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Encryption.DecryptionConfiguration` | Type declaration (class) | ✓ | ✓ |
| `Encryption.DecryptionConfiguration` | `DecryptionConfiguration()` | ✓ | ✓ |
| `Encryption.DecryptionConfiguration` | `void Dispose()` | ✓ | ✓ |
| `Encryption.DecryptionConfiguration` | `property double CacheLifetimeSeconds { get; set; }` | ✓ | ✓ |

Default cache lifetime is 600 seconds. Finite non-negative values up to
`TimeSpan.MaxValue.TotalSeconds` are accepted; zero disables client/KEK reuse.
See [CryptoFactory](CryptoFactory.md) for cache partition, expiry, and lifecycle
semantics. Disposed configuration access throws.
