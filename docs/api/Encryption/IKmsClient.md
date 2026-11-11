# Encryption.IKmsClient

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Encryption.IKmsClient` | Type declaration (interface) | ✓ | ✓ |
| `Encryption.IKmsClient` | `byte[] UnwrapKey(string wrappedKey, string masterKeyIdentifier)` | ✓ | ✓ |
| `Encryption.IKmsClient` | `string WrapKey(byte[] keyBytes, string masterKeyIdentifier)` | ✓ | ✓ |

`WrapKey` receives a temporary key copy, erased when the call returns; clients
must not retain the input. `UnwrapKey` must return a newly allocated 16- or
32-byte key and transfer ownership to the caller, which copies and erases it.
Wrapped strings are opaque to the factory and must be nonempty valid UTF-8.
Clients implement authentication and authorization for their own wrapping
scheme; there is no built-in cloud provider or credential discovery.
