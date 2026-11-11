# SizeStatisticsLevel

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `Enum` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `SizeStatisticsLevel` | Type declaration (enum) | ✓ | ✗ |
| `SizeStatisticsLevel` | `const ParquetSharp.SizeStatisticsLevel ColumnChunk = 1` | ✓ | ✗ |
| `SizeStatisticsLevel` | `const ParquetSharp.SizeStatisticsLevel None = 0` | ✓ | ✗ |
| `SizeStatisticsLevel` | `const ParquetSharp.SizeStatisticsLevel PageAndColumnChunk = 2` | ✓ | ✗ |

Retained for signature compatibility with `WriterPropertiesBuilder.SetSizeStatisticsLevel` and `WriterProperties.SizeStatisticsLevel`, which throw `NotImplementedException`.
