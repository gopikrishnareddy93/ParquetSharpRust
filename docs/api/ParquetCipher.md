# ParquetCipher

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `Enum` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ParquetCipher` | Type declaration (enum) | ✓ | ✓ |
| `ParquetCipher` | `const ParquetSharp.ParquetCipher AesGcmCtrV1 = 1` | ✓ | ✗ |
| `ParquetCipher` | `const ParquetSharp.ParquetCipher AesGcmV1 = 0` | ✓ | ✓ |

The `AesGcmCtrV1` constant is retained for source compatibility, but selecting it throws `NotSupportedException`; only `AesGcmV1` is supported by the encryption backend.
