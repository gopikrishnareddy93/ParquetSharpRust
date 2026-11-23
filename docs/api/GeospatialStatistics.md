# GeospatialStatistics

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `GeospatialStatistics` | Type declaration (class) | ✗ | ✓ |
| `GeospatialStatistics` | `ctor(ParquetSharp.BoundingBox? boundingBox, IReadOnlyList<int>? geospatialTypes)` | ✗ | ✓ |
| `GeospatialStatistics` | `bool Equals(ParquetSharp.GeospatialStatistics? other)` | ✗ | ✓ |
| `GeospatialStatistics` | `string ToString()` | ✗ | ✓ |
| `GeospatialStatistics` | `property ParquetSharp.BoundingBox? BoundingBox { get; }` | ✗ | ✓ |
| `GeospatialStatistics` | `property IReadOnlyList<int>? GeospatialTypes { get; }` | ✗ | ✓ |
