# ColumnInspectionSummary

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ColumnInspectionSummary` | Type declaration (class) | ✗ | ✓ |
| `ColumnInspectionSummary` | `ColumnInspectionSummary()` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property double AverageBytesPerValue { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property double AverageUncompressedBytesPerValue { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long BloomFilterBytes { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property int ColumnIndex { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long ColumnIndexBytes { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property string ColumnName { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property string ColumnPath { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property ParquetSharp.Compression Compression { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property double CompressionRatio { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long DefinitionLevelHistogramBytes { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property int DictionaryDataPageCount { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property double DictionaryFallbackRatio { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property int DictionaryPageCount { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long? DistinctCount { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property IReadOnlyList<ParquetSharp.Encoding> Encodings { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property int FallbackPlainDataPageCount { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property double FileSizeSharePercent { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property bool HasBloomFilter { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property bool HasColumnIndex { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property bool HasDictionaryFallback { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property bool HasOffsetIndex { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property bool HasSizeStatistics { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property bool HasStatistics { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property string LogicalType { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property string? MaxValue { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property string? MinValue { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long? NanCount { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long? NullCount { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long OffsetIndexBytes { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property ParquetSharp.PageIndexInspectionSummary? PageIndexSummary { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property ParquetSharp.PhysicalType PhysicalType { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property int PlainDataPageCount { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long RepetitionLevelHistogramBytes { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long SizeStatisticsBytes { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property ParquetSharp.ColumnStatisticsSummary? Statistics { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long StatisticsBytes { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property bool StatisticsValuesRedacted { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long TotalCompressedBytes { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long TotalUncompressedBytes { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long TotalValues { get; init; }` | ✗ | ✓ |
| `ColumnInspectionSummary` | `property long? UnencodedByteArrayDataBytes { get; init; }` | ✗ | ✓ |
