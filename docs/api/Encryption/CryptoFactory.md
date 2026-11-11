# Encryption.CryptoFactory

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Encryption.CryptoFactory` | Type declaration (class) | ✓ | ✓ |
| `Encryption.CryptoFactory` | `CryptoFactory(ParquetSharp.Encryption.CryptoFactory.KmsClientFactory kmsClientFactory)` | ✓ | ✓ |
| `Encryption.CryptoFactory` | `void Dispose()` | ✓ | ✓ |
| `Encryption.CryptoFactory` | `ParquetSharp.FileDecryptionProperties GetFileDecryptionProperties(ParquetSharp.Encryption.KmsConnectionConfig connectionConfig, ParquetSharp.Encryption.DecryptionConfiguration decryptionConfig, string filePath)` | ✓ | ✓ |
| `Encryption.CryptoFactory` | `ParquetSharp.FileEncryptionProperties GetFileEncryptionProperties(ParquetSharp.Encryption.KmsConnectionConfig connectionConfig, ParquetSharp.Encryption.EncryptionConfiguration encryptionConfig, string filePath)` | ✓ | ✓ |
| `Encryption.CryptoFactory` | `void RotateMasterKeys(ParquetSharp.Encryption.KmsConnectionConfig connectionConfig, string parquetFilePath, bool doubleWrapping, double cacheLifetimeSeconds)` | ✓ | ✗ |

## Supported behavior

The managed factory produces and retrieves Arrow's `PKMT1` internal key material,
using the existing UTF-8 key metadata and native key-retriever callback. Single
wrapping calls the supplied KMS directly. Double wrapping uses random 128-bit
KEKs and 16-byte KEK IDs, with local AES-GCM wrapping of each DEK; the decoded
KEK ID is the AAD and the base64 payload contains nonce, ciphertext, and tag.
This format is verified in both directions against ParquetSharp 25.0.1 with a
deterministic in-process KMS, not a cloud integration.

Supports AES-GCM V1, 128/256-bit random data keys, uniform or selective column
encryption, encrypted or signed plaintext footers, and internal material only.
`filePath` is optional and has no role for internal material; no sidecar files
are opened. External material and rotation are unsupported. AES-GCM-CTR and
192-bit data keys are rejected.

Clients and write/read KEKs are cached separately within a factory. Cache
identity includes token, instance ID/URL, and custom configuration; KEK entries
also include the master ID (and wrapped material for reads). Lifetimes are
measured monotonically from insertion, not extended on access, and expired
entries are erased/evicted on the next toolkit operation. A zero lifetime
disables reuse. DEKs are never cached. Instance/custom settings are snapshotted;
decryption properties share a refreshable token with their connection, so new
KMS lookups use refreshed credentials and cannot reuse old-token cache entries.
This deliberately uses a
stricter cache partition than Arrow's token/instance client cache.

Disposal rejects new factory operations and clears cached keys. Previously
created properties/clones/readers remain usable through their rooted retriever,
without caching after factory disposal. KMS callbacks are synchronous;
exceptions from factory/unwrap callbacks propagate unchanged through native
reads. Clients are caller-owned: the factory does not dispose them. Temporary
wrap inputs and transferred unwrap results are erased. Managed strings,
including access tokens, cannot be securely erased.

Protocol reference: Apache Arrow 22.0.0,
`cpp/src/parquet/encryption/key_material.h`, `file_key_wrapper.cc`,
`file_key_unwrapper.cc`, and `key_toolkit_internal.cc`.
