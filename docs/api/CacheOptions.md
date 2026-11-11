# CacheOptions

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `ValueType` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `CacheOptions` | Type declaration (struct) | ✓ | ✗ |
| `CacheOptions` | `CacheOptions(long hole_size_limit, long range_size_limit, bool lazy, long prefetch_limit)` | ✓ | ✗ |
| `CacheOptions` | `long hole_size_limit` | ✓ | ✗ |
| `CacheOptions` | `bool lazy` | ✓ | ✗ |
| `CacheOptions` | `long prefetch_limit` | ✓ | ✗ |
| `CacheOptions` | `long range_size_limit` | ✓ | ✗ |

Retained for signature compatibility with `Arrow.ArrowReaderProperties.CacheOptions`; setting non-default cache options throws `NotSupportedException` because the snapshot reader does not perform Arrow range caching.
