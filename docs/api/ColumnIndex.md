# ColumnIndex

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ColumnIndex` | Type declaration (class) | ✗ | ✓ |
| `ColumnIndex` | `void Dispose()` | ✗ | ✓ |
| `ColumnIndex` | `IReadOnlyList<long>? GetDefinitionLevelHistogram(int pageIndex)` | ✗ | ✓ |
| `ColumnIndex` | `long? GetNanCount(int pageIndex)` | ✗ | ✓ |
| `ColumnIndex` | `long? GetNullCount(int pageIndex)` | ✗ | ✓ |
| `ColumnIndex` | `IReadOnlyList<long>? GetRepetitionLevelHistogram(int pageIndex)` | ✗ | ✓ |
| `ColumnIndex` | `bool IsNullPage(int pageIndex)` | ✗ | ✓ |
| `ColumnIndex` | `property ParquetSharp.BoundaryOrder BoundaryOrder { get; }` | ✗ | ✓ |
| `ColumnIndex` | `property IReadOnlyList<long>? DefinitionLevelHistograms { get; }` | ✗ | ✓ |
| `ColumnIndex` | `property bool HasNullCounts { get; }` | ✗ | ✓ |
| `ColumnIndex` | `property bool IsSorted { get; }` | ✗ | ✓ |
| `ColumnIndex` | `property IReadOnlyList<byte[]?> MaxValuesBytes { get; }` | ✗ | ✓ |
| `ColumnIndex` | `property IReadOnlyList<object?> MaxValuesUntyped { get; }` | ✗ | ✓ |
| `ColumnIndex` | `property IReadOnlyList<byte[]?> MinValuesBytes { get; }` | ✗ | ✓ |
| `ColumnIndex` | `property IReadOnlyList<object?> MinValuesUntyped { get; }` | ✗ | ✓ |
| `ColumnIndex` | `property IReadOnlyList<long>? NanCounts { get; }` | ✗ | ✓ |
| `ColumnIndex` | `property IReadOnlyList<long>? NullCounts { get; }` | ✗ | ✓ |
| `ColumnIndex` | `property IReadOnlyList<bool> NullPages { get; }` | ✗ | ✓ |
| `ColumnIndex` | `property int NumPages { get; }` | ✗ | ✓ |
| `ColumnIndex` | `property ParquetSharp.PhysicalType PhysicalType { get; }` | ✗ | ✓ |
| `ColumnIndex` | `property IReadOnlyList<long>? RepetitionLevelHistograms { get; }` | ✗ | ✓ |
