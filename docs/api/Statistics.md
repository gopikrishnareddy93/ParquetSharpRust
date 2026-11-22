# Statistics

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Statistics` | Type declaration (class) | ✓ | ✓ |
| `Statistics` | `void Dispose()` | ✓ | ✓ |
| `Statistics` | `property long DistinctCount { get; }` | ✓ | ✓ |
| `Statistics` | `property bool HasMinMax { get; }` | ✓ | ✓ |
| `Statistics` | `property bool HasNanCount { get; }` | ✗ | ✓ |
| `Statistics` | `property bool IsMaxValueExact { get; }` | ✓ | ✓ |
| `Statistics` | `property bool IsMinValueExact { get; }` | ✓ | ✓ |
| `Statistics` | `property object MaxUntyped { get; }` | ✓ | ✓ |
| `Statistics` | `property object MinUntyped { get; }` | ✓ | ✓ |
| `Statistics` | `property long? NanCount { get; }` | ✗ | ✓ |
| `Statistics` | `property long NullCount { get; }` | ✓ | ✓ |
| `Statistics` | `property long NumValues { get; }` | ✓ | ✓ |
| `Statistics` | `property ParquetSharp.PhysicalType PhysicalType { get; }` | ✓ | ✓ |
