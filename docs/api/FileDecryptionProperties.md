# FileDecryptionProperties

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `FileDecryptionProperties` | Type declaration (class) | ✓ | ✓ |
| `FileDecryptionProperties` | `byte[] ColumnKey(string columPath)` | ✓ | ✓ |
| `FileDecryptionProperties` | `ParquetSharp.FileDecryptionProperties DeepClone()` | ✓ | ✓ |
| `FileDecryptionProperties` | `void Dispose()` | ✓ | ✓ |
| `FileDecryptionProperties` | `property string AadPrefix { get; }` | ✓ | ✓ |
| `FileDecryptionProperties` | `property ParquetSharp.AadPrefixVerifier AadPrefixVerifier { get; }` | ✓ | ✗ |
| `FileDecryptionProperties` | `property bool CheckPlaintextFooterIntegrity { get; }` | ✓ | ✓ |
| `FileDecryptionProperties` | `property byte[] FooterKey { get; }` | ✓ | ✓ |
| `FileDecryptionProperties` | `property ParquetSharp.DecryptionKeyRetriever KeyRetriever { get; }` | ✓ | ✓ |
| `FileDecryptionProperties` | `property bool PlaintextFilesAllowed { get; }` | ✓ | ✗ |

KMS properties produced by `Encryption.CryptoFactory` root their managed key
retriever. Deep clones own independent file-specific KMS instance resolution
state; user-supplied retrievers retain their existing shared identity.

`AadPrefixVerifier` and `PlaintextFilesAllowed` are signature-only placeholders;
their getters throw `NotImplementedException`. parquet 60.0.0 keeps
`ParquetMetaData::file_decryptor` and `FileDecryptor::file_aad` crate-private and
exposes no authenticated reader AAD snapshot/verifier callback. It also exposes
no plaintext-file policy option or public file-encryption-state accessor,
including for signed plaintext footers. No policy is simulated by scanning
ciphertext, guessing footer lengths, or trusting an unauthenticated prefix.
