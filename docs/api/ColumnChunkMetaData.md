# ColumnChunkMetaData

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ColumnChunkMetaData` | Type declaration (class) | ✓ | ✓ |
| `ColumnChunkMetaData` | `void Dispose()` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property long? BloomFilterLength { get; }` | ✗ | ✓ |
| `ColumnChunkMetaData` | `property long? BloomFilterOffset { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.ColumnIndex? ColumnIndex { get; }` | ✗ | ✓ |
| `ColumnChunkMetaData` | `property int? ColumnIndexLength { get; }` | ✗ | ✓ |
| `ColumnChunkMetaData` | `property long? ColumnIndexOffset { get; }` | ✗ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.Compression Compression { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.ColumnCryptoMetaData CryptoMetadata { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property long DataPageOffset { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property long? DictionaryPageOffset { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.Encoding[] Encodings { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.PageEncodingStats[] EncodingStats { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property long FileOffset { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.GeospatialStatistics? GeospatialStatistics { get; }` | ✗ | ✓ |
| `ColumnChunkMetaData` | `property long? IndexPageOffset { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property bool IsStatsSet { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property IReadOnlyDictionary<string, string> KeyValueMetadata { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property long NumValues { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.OffsetIndex? OffsetIndex { get; }` | ✗ | ✓ |
| `ColumnChunkMetaData` | `property int? OffsetIndexLength { get; }` | ✗ | ✓ |
| `ColumnChunkMetaData` | `property long? OffsetIndexOffset { get; }` | ✗ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.SizeStatistics? SizeStatistics { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.Statistics Statistics { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property long TotalCompressedSize { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property long TotalUncompressedSize { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.PhysicalType Type { get; }` | ✓ | ✓ |
