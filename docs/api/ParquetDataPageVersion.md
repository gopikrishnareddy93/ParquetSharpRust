# ParquetDataPageVersion

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `Enum` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ParquetDataPageVersion` | Type declaration (enum) | ✓ | ✓ |
| `ParquetDataPageVersion` | `const ParquetSharp.ParquetDataPageVersion V1 = 0` | ✓ | ✗ |
| `ParquetDataPageVersion` | `const ParquetSharp.ParquetDataPageVersion V2 = 1` | ✓ | ✓ |

The `V1` enum value is retained for source compatibility, but selecting it is rejected; only v2 data pages are emitted.
