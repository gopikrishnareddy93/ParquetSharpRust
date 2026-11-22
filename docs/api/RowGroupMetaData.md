# RowGroupMetaData

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `RowGroupMetaData` | Type declaration (class) | ✓ | ✓ |
| `RowGroupMetaData` | `ParquetSharp.ColumnChunkMetaData GetColumnChunkMetaData(int i)` | ✓ | ✓ |
| `RowGroupMetaData` | `ParquetSharp.ColumnIndex? GetColumnIndex(int i)` | ✗ | ✓ |
| `RowGroupMetaData` | `ParquetSharp.OffsetIndex? GetOffsetIndex(int i)` | ✗ | ✓ |
| `RowGroupMetaData` | `ParquetSharp.WriterProperties.SortingColumn[] SortingColumns()` | ✓ | ✓ |
| `RowGroupMetaData` | `property long? FileOffset { get; }` | ✓ | ✓ |
| `RowGroupMetaData` | `property int NumColumns { get; }` | ✓ | ✓ |
| `RowGroupMetaData` | `property long NumRows { get; }` | ✓ | ✓ |
| `RowGroupMetaData` | `property short? Ordinal { get; }` | ✓ | ✓ |
| `RowGroupMetaData` | `property ParquetSharp.SchemaDescriptor Schema { get; }` | ✓ | ✓ |
| `RowGroupMetaData` | `property long TotalByteSize { get; }` | ✓ | ✓ |
| `RowGroupMetaData` | `property long TotalCompressedSize { get; }` | ✓ | ✓ |
