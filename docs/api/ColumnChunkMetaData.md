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
| `ColumnChunkMetaData` | `property ParquetSharp.Compression Compression { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.ColumnCryptoMetaData CryptoMetadata { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.Encoding[] Encodings { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property long FileOffset { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property bool IsStatsSet { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property long NumValues { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.Statistics Statistics { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property long TotalCompressedSize { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property long TotalUncompressedSize { get; }` | ✓ | ✓ |
| `ColumnChunkMetaData` | `property ParquetSharp.PhysicalType Type { get; }` | ✓ | ✓ |
