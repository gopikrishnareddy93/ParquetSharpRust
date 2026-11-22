# WriterProperties

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `WriterProperties` | Type declaration (class) | ✓ | ✓ |
| `WriterProperties` | `bool BloomFilterEnabled(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterProperties` | `bool BloomFilterEnabled(string path)` | ✗ | ✓ |
| `WriterProperties` | `double BloomFilterFpp(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterProperties` | `double BloomFilterFpp(string path)` | ✗ | ✓ |
| `WriterProperties` | `ulong BloomFilterNdv(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterProperties` | `ulong BloomFilterNdv(string path)` | ✗ | ✓ |
| `WriterProperties` | `int CompressionLevel(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterProperties` | `ParquetSharp.Compression Compression(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterProperties` | `bool DictionaryEnabled(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterProperties` | `void Dispose()` | ✓ | ✓ |
| `WriterProperties` | `ParquetSharp.Encoding Encoding(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterProperties` | `static ParquetSharp.WriterProperties GetDefaultWriterProperties()` | ✓ | ✓ |
| `WriterProperties` | `ulong MaxStatisticsSize(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterProperties` | `ParquetSharp.WriterProperties.SortingColumn[] SortingColumns()` | ✓ | ✓ |
| `WriterProperties` | `bool StatisticsEnabled(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterProperties` | `bool WritePageIndexForPath(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterProperties` | `property string CreatedBy { get; }` | ✓ | ✓ |
| `WriterProperties` | `property long DataPageSize { get; }` | ✓ | ✓ |
| `WriterProperties` | `property ParquetSharp.ParquetDataPageVersion DataPageVersion { get; }` | ✓ | ✓ |
| `WriterProperties` | `property bool DefaultBloomFilterEnabled { get; }` | ✗ | ✓ |
| `WriterProperties` | `property double DefaultBloomFilterFpp { get; }` | ✗ | ✓ |
| `WriterProperties` | `property ulong? DefaultBloomFilterNdv { get; }` | ✗ | ✓ |
| `WriterProperties` | `property ParquetSharp.Encoding DictionaryIndexEncoding { get; }` | ✓ | ✓ |
| `WriterProperties` | `property ParquetSharp.Encoding DictionaryPageEncoding { get; }` | ✓ | ✓ |
| `WriterProperties` | `property long DictionaryPagesizeLimit { get; }` | ✓ | ✓ |
| `WriterProperties` | `property ParquetSharp.FileEncryptionProperties FileEncryptionProperties { get; }` | ✓ | ✓ |
| `WriterProperties` | `property long MaxRowGroupLength { get; }` | ✓ | ✓ |
| `WriterProperties` | `property ParquetSharp.MemoryPool MemoryPool { get; }` | ✓ | ✗ |
| `WriterProperties` | `property bool PageChecksumEnabled { get; }` | ✓ | ✓ |
| `WriterProperties` | `property ParquetSharp.SizeStatisticsLevel SizeStatisticsLevel { get; }` | ✓ | ✓ |
| `WriterProperties` | `property bool StoreDecimalAsInteger { get; }` | ✓ | ✓ |
| `WriterProperties` | `property ParquetSharp.ParquetVersion Version { get; }` | ✓ | ✓ |
| `WriterProperties` | `property long WriteBatchSize { get; }` | ✓ | ✓ |
| `WriterProperties` | `property bool WritePageIndex { get; }` | ✓ | ✓ |

`Encoding(path)` returns `Unknown` when no explicit global or per-column fallback has been selected. The native writer still uses `Plain` as its fallback in that case.

`StoreDecimalAsInteger` reports the immutable, opt-in decimal layout policy; precision above 18 remains fixed-length binary. `WritePageIndex` reports the global default, while `WritePageIndexForPath(path)` resolves column overrides. `PageChecksumEnabled` reports whether page CRC32 checksum emission (`PageHeader.crc`) is enabled. `BloomFilterEnabled`, `BloomFilterFpp`, and `BloomFilterNdv` resolve per-column overrides with fallback to the global defaults. `MaxStatisticsSize(path)` and `SizeStatisticsLevel` report the configured statistics truncation limit and size-statistics level.
