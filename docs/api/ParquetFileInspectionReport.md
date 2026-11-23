# ParquetFileInspectionReport

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ParquetFileInspectionReport` | Type declaration (class) | ✗ | ✓ |
| `ParquetFileInspectionReport` | `ParquetFileInspectionReport()` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `string ToJson(bool indented)` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property bool AreRowGroupsConsistentlyUndersized { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property double ByteSizeSkewRatio { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property IReadOnlyList<ParquetSharp.ColumnInspectionSummary> Columns { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property string CreatedBy { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property int FooterMetadataBytes { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property bool HasTrailingTinyRowGroup { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property IReadOnlyDictionary<string, string>? KeyValueMetadata { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property int KeyValueMetadataCount { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property bool KeyValueMetadataRedacted { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property long MaxCompressedBytes { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property long MaxRows { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property long MaxUncompressedBytes { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property double MedianCompressedBytes { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property double MedianRows { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property double MedianUncompressedBytes { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property long MinCompressedBytes { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property long MinRows { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property long MinUncompressedBytes { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property int NumColumns { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property int NumRowGroups { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property long NumRows { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property int NumSchemaElements { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property double OverallCompressionRatio { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property ParquetSharp.ParquetVersion ParquetVersion { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property double RowCountSkewRatio { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property ParquetSharp.RowGroupDistributionSummary RowGroupDistribution { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property IReadOnlyList<ParquetSharp.RowGroupSummary> RowGroups { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property string SchemaName { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property string SchemaVersion { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property int TooLargeRowGroupCount { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property int TooSmallRowGroupCount { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property long TotalCompressedBytes { get; init; }` | ✗ | ✓ |
| `ParquetFileInspectionReport` | `property long TotalUncompressedBytes { get; init; }` | ✗ | ✓ |
