# ParquetInspectionOptions

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ParquetInspectionOptions` | Type declaration (class) | ✗ | ✓ |
| `ParquetInspectionOptions` | `ParquetInspectionOptions()` | ✗ | ✓ |
| `ParquetInspectionOptions` | `static property ParquetSharp.ParquetInspectionOptions Default { get; }` | ✗ | ✓ |
| `ParquetInspectionOptions` | `property bool IncludeColumnStatisticsValues { get; init; }` | ✗ | ✓ |
| `ParquetInspectionOptions` | `property bool IncludeKeyValueMetadata { get; init; }` | ✗ | ✓ |
| `ParquetInspectionOptions` | `property bool IncludePageIndexSummary { get; init; }` | ✗ | ✓ |

Controls redaction and detail in [`ParquetInspector.Inspect`](ParquetInspector.md). By default, `IncludeColumnStatisticsValues` and `IncludeKeyValueMetadata` are `false` (redacted for privacy) and `IncludePageIndexSummary` is `true`.
