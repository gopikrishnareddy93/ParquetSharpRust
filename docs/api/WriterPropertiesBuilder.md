# WriterPropertiesBuilder

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `WriterPropertiesBuilder` | Type declaration (class) | ✓ | ✓ |
| `WriterPropertiesBuilder` | `WriterPropertiesBuilder()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterProperties Build()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder BloomFilterFpp(ParquetSharp.Schema.ColumnPath path, double fpp)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder BloomFilterFpp(double fpp)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder BloomFilterFpp(string path, double fpp)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder BloomFilterNdv(ParquetSharp.Schema.ColumnPath path, long ndv)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder BloomFilterNdv(ParquetSharp.Schema.ColumnPath path, ulong ndv)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder BloomFilterNdv(long ndv)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder BloomFilterNdv(string path, long ndv)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder BloomFilterNdv(string path, ulong ndv)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder BloomFilterNdv(ulong ndv)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder CompressionLevel(ParquetSharp.Schema.ColumnPath path, int compressionLevel)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder CompressionLevel(int compressionLevel)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder CompressionLevel(string path, int compressionLevel)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder Compression(ParquetSharp.Compression codec)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder Compression(ParquetSharp.Schema.ColumnPath path, ParquetSharp.Compression codec)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder Compression(string path, ParquetSharp.Compression codec)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder CreatedBy(string createdBy)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DataPageVersion(ParquetSharp.ParquetDataPageVersion dataPageVersion)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DataPagesize(long pageSize)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DictionaryPagesizeLimit(long dictionaryPagesizeLimit)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisableBloomFilter()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisableBloomFilter(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisableBloomFilter(string path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisableDictionary()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisableDictionary(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisableDictionary(string path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisablePageChecksum()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisableStatistics()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisableStatistics(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisableStatistics(string path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisableStoreDecimalAsInteger()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisableWritePageIndex()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisableWritePageIndex(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder DisableWritePageIndex(string path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `void Dispose()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnableBloomFilter()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnableBloomFilter(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnableBloomFilter(string path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnableDictionary()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnableDictionary(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnableDictionary(string path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnablePageChecksum()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnableStatistics()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnableStatistics(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnableStatistics(string path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnableStoreDecimalAsInteger()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnableWritePageIndex()` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnableWritePageIndex(ParquetSharp.Schema.ColumnPath path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder EnableWritePageIndex(string path)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder Encoding(ParquetSharp.Encoding encoding)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder Encoding(ParquetSharp.Schema.ColumnPath path, ParquetSharp.Encoding encoding)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder Encoding(string path, ParquetSharp.Encoding encoding)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder Encryption(ParquetSharp.FileEncryptionProperties fileEncryptionProperties)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder MaxRowGroupLength(long maxRowGroupLength)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder MemoryPool(ParquetSharp.MemoryPool memoryPool)` | ✓ | ✗ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder SetMaxStatisticsSize(ulong maxStatisticsSize)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder SetSizeStatisticsLevel(ParquetSharp.SizeStatisticsLevel level)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder SortingColumns(ParquetSharp.WriterProperties.SortingColumn[] sortingColumns)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder SortingColumns(ReadOnlySpan<ParquetSharp.WriterProperties.SortingColumn> sortingColumns)` | ✗ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder Version(ParquetSharp.ParquetVersion version)` | ✓ | ✓ |
| `WriterPropertiesBuilder` | `ParquetSharp.WriterPropertiesBuilder WriteBatchSize(long writeBatchSize)` | ✓ | ✓ |

Fallback encoding setters support `Plain`, `Rle`, `DeltaBinaryPacked`, `DeltaLengthByteArray`, `DeltaByteArray`, `ByteStreamSplit`, and `Alp`. Dictionary encodings are managed through dictionary settings; deprecated `BitPacked` is rejected.

Compression setters support `Uncompressed`, `Snappy`, `Gzip` (levels `0..9`), `Brotli` (levels `0..11`), `Zstd` (levels `1..22`), and `Lz4` / `Lz4Frame` (`LZ4_RAW`); `Bz2`, `Lz4Hadoop`, and `Lzo` are rejected.

Decimal-as-integer storage is opt-in: precision 1..9 uses INT32, 10..18 uses INT64, and 19..29 retains fixed-length bytes. Disabling restores fixed-length storage. Schema snapshots and physical/logical writers use the same selected layout.

Per-column page-index overrides take precedence over the global policy, regardless of call order, and cover both column indexes and offset indexes. Only indexed columns require statistics. Mixed per-column index policies are rejected for encrypted output: the encryption backend cannot suppress offset indexes per column.

`EnablePageChecksum()` and `DisablePageChecksum()` control whether the native Rust writer computes and writes CRC32 checksums in page headers (`PageHeader.crc`). Checksums are disabled by default unless enabled via the builder or `DefaultWriterProperties.PageChecksumEnabled`.

`EnableBloomFilter()`, `DisableBloomFilter()`, `BloomFilterFpp(...)`, and `BloomFilterNdv(...)` configure xxHash Split-Block Bloom filters globally or per column. Setting FPP (`(0.0, 1.0)`) or NDV (`> 0`) implicitly enables the Bloom filter for that scope.

`SetMaxStatisticsSize(ulong)` configures the byte-length truncation threshold for variable-length min/max statistics, and `SetSizeStatisticsLevel(SizeStatisticsLevel)` controls whether `SizeStatistics` and page-index level histograms are emitted (`None`, `ColumnChunk`, or `PageAndColumnChunk`). `MemoryPool` remains unimplemented because the Rust writer does not accept a custom allocator.
