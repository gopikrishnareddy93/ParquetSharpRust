# Encryption.EncryptionConfiguration

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Encryption.EncryptionConfiguration` | Type declaration (class) | ✓ | ✓ |
| `Encryption.EncryptionConfiguration` | `EncryptionConfiguration(string footerKey)` | ✓ | ✓ |
| `Encryption.EncryptionConfiguration` | `void Dispose()` | ✓ | ✓ |
| `Encryption.EncryptionConfiguration` | `property double CacheLifetimeSeconds { get; set; }` | ✓ | ✓ |
| `Encryption.EncryptionConfiguration` | `property IReadOnlyDictionary<string, IReadOnlyList<string>> ColumnKeys { get; set; }` | ✓ | ✓ |
| `Encryption.EncryptionConfiguration` | `property int DataKeyLengthBits { get; set; }` | ✓ | ✓ |
| `Encryption.EncryptionConfiguration` | `property bool DoubleWrapping { get; set; }` | ✓ | ✓ |
| `Encryption.EncryptionConfiguration` | `property ParquetSharp.ParquetCipher EncryptionAlgorithm { get; set; }` | ✓ | ✓ |
| `Encryption.EncryptionConfiguration` | `property string FooterKey { get; set; }` | ✓ | ✓ |
| `Encryption.EncryptionConfiguration` | `property bool InternalKeyMaterial { get; set; }` | ✓ | ✓ |
| `Encryption.EncryptionConfiguration` | `property bool PlaintextFooter { get; set; }` | ✓ | ✓ |
| `Encryption.EncryptionConfiguration` | `property bool UniformEncryption { get; set; }` | ✓ | ✓ |

Defaults match Arrow: AES-GCM V1, encrypted footer, double wrapping, internal
material, 128-bit DEKs, 600-second cache lifetime, no column selection, and
uniform encryption off. Before producing properties, select exactly one of
uniform encryption or a nonempty column map and provide a nonempty footer
master key ID. Column maps/lists are copied and exposed as read-only values;
duplicate paths, empty master IDs, and empty column lists are rejected.

Supports 128/256-bit DEKs; 192-bit keys and AES-GCM-CTR are backend-blocked and
rejected by setters. `InternalKeyMaterial = false` throws because sidecar
material/rotation are not implemented. Lifetimes must be finite, non-negative,
and no larger than `TimeSpan.MaxValue.TotalSeconds`; zero disables cache reuse.
Disposed configuration access throws.
