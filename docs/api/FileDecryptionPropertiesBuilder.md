# FileDecryptionPropertiesBuilder

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `FileDecryptionPropertiesBuilder` | Type declaration (class) | ✓ | ✓ |
| `FileDecryptionPropertiesBuilder` | `FileDecryptionPropertiesBuilder()` | ✓ | ✓ |
| `FileDecryptionPropertiesBuilder` | `ParquetSharp.FileDecryptionPropertiesBuilder AadPrefixVerifier(ParquetSharp.AadPrefixVerifier aadPrefixVerifier)` | ✓ | ✗ |
| `FileDecryptionPropertiesBuilder` | `ParquetSharp.FileDecryptionPropertiesBuilder AadPrefix(string aadPrefix)` | ✓ | ✓ |
| `FileDecryptionPropertiesBuilder` | `ParquetSharp.FileDecryptionProperties Build()` | ✓ | ✓ |
| `FileDecryptionPropertiesBuilder` | `ParquetSharp.FileDecryptionPropertiesBuilder ColumnKeys(ParquetSharp.ColumnDecryptionProperties[] columnDecryptionProperties)` | ✓ | ✓ |
| `FileDecryptionPropertiesBuilder` | `ParquetSharp.FileDecryptionPropertiesBuilder DisableFooterSignatureVerification()` | ✓ | ✓ |
| `FileDecryptionPropertiesBuilder` | `void Dispose()` | ✓ | ✓ |
| `FileDecryptionPropertiesBuilder` | `ParquetSharp.FileDecryptionPropertiesBuilder FooterKey(byte[] footerKey)` | ✓ | ✓ |
| `FileDecryptionPropertiesBuilder` | `ParquetSharp.FileDecryptionPropertiesBuilder KeyRetriever(ParquetSharp.DecryptionKeyRetriever keyRetriever)` | ✓ | ✓ |
| `FileDecryptionPropertiesBuilder` | `ParquetSharp.FileDecryptionPropertiesBuilder PlaintextFilesAllowed()` | ✓ | ✗ |

These placeholders do not alter decryption behavior or security policy.
