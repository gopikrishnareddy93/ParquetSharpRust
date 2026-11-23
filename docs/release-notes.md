# 0.9.0

## Highlights

- Added `ParquetInspector` (`Inspect` overloads for file paths, `Stream`, `ParquetFileReader`, and `FileMetaData`, plus `FileMetaData.Inspect(ParquetInspectionOptions?)`) and structured report models (`ParquetFileInspectionReport`, `ParquetInspectionOptions`, `RowGroupDistributionSummary`, `RowGroupSummary`, `ColumnInspectionSummary`, `ColumnStatisticsSummary`, and `PageIndexInspectionSummary`) with deterministic JSON serialization (`ToJson(bool indented = true)`) and privacy-safe `IncludeSampleStatisticsValues = false` redaction.
- Added `ParquetTuningAdvisor` (`Analyze` overloads and `AnalyzeSample(Apache.Arrow.RecordBatch, TuningGoal)`), `ParquetTuningReport` (`ApplyTo(WriterPropertiesBuilder)`, `ApplyTo(ReaderProperties)`, `ToCSharpBuilderCode`, `ToJson`), `TuningRecommendation`, `TuningGoal` (`Balanced`, `MaxWriteThroughput`, `MinFileSize`, `FastSelectiveReads`, `LowMemory`), `TuningSeverity`, and `TuningImpact`, implementing deterministic tuning rules `PSR_TUNE_001` through `PSR_TUNE_007`.
- Added live active row-group sizing (`InProgressRows`, `EstimatedInProgressBytes`, `EstimatedMemoryBytes`) on `ParquetFileWriter`, `RowGroupWriter`, `Arrow.FileWriter`, and `RowOriented.ParquetRowWriter<TTuple>` backed by Rust `SerializedFileWriter` / `SerializedRowGroupWriter` metrics, plus `GetMetricsSnapshot()` (`WriterMetricsSnapshot` and `ReaderMetricsSnapshot`) across writers and readers and `System.Diagnostics.Metrics` instrumentation under `ParquetSharpRustTelemetry.MeterName` (`Meter("ParquetSharpRust")`).
- Added the [Diagnostics, Automated Tuning & Live Telemetry Guide](diagnostics-and-tuning.md), embedded AI agent skill (`skills/parquetsharprust/SKILL.md`), `llms.txt` documentation index, and repository coding agent instructions (`AGENTS.md`, `.github/copilot-instructions.md`, and `.github/instructions/*.instructions.md`), with `skills/parquetsharprust/SKILL.md` and `llms.txt` bundled directly inside the NuGet package.

# 0.8.0

## Highlights

- Added Parquet 2.11.0 `GEOMETRY` and `GEOGRAPHY` logical type support (`GeometryLogicalType`, `GeographyLogicalType`, `EdgeInterpolationAlgorithm`, `LogicalType.Geometry(string? crs = null)`, and `LogicalType.Geography(string? crs = null, EdgeInterpolationAlgorithm algorithm = EdgeInterpolationAlgorithm.Spherical)`) across `PrimitiveNode`, `Column<ByteArray>`, `SchemaDescriptor`, `ColumnDescriptor`, physical (`ByteArray` / `byte[]`), logical (`byte[]` / `byte[]?`), and Apache Arrow (`BinaryArray` / `BinaryType`) readers and writers.
- Added `GeospatialStatistics` and `BoundingBox` (`XMin`, `XMax`, `YMin`, `YMax`, `ZMin`, `ZMax`, `MMin`, `MMax`, `GeospatialTypes`) on `ColumnChunkMetaData.GeospatialStatistics`, backed by a zero-dependency ISO WKB `GeoStatsAccumulatorFactory` in Rust that computes 2D/Z/M/ZM spatial bounding boxes and distinct WKB geometry type codes for `GEOMETRY` columns.
- Added Parquet 2.14.0 `FILE` logical type support on group nodes (`LogicalTypeEnum.File = 20`, `FileLogicalType`, `LogicalType.File()`) with full schema round-trip and validation for external file reference groups (`uri` required `STRING` leaf plus optional `offset`, `size`, and `data` fields).

# 0.7.0

## Highlights

- Added `SizeStatistics` (`UnencodedByteArrayDataBytes`, `RepetitionLevelHistogram`, `DefinitionLevelHistogram`, `IsValid`) on `ColumnChunkMetaData`, plus `WriterPropertiesBuilder.SetSizeStatisticsLevel(SizeStatisticsLevel)` (`None`, `ColumnChunk`, `PageAndColumnChunk`), `SetMaxStatisticsSize(ulong)`, `WriterProperties.SizeStatisticsLevel`, and `WriterProperties.MaxStatisticsSize(ColumnPath)`.
- Exposed `Statistics.IsMinValueExact`, `Statistics.IsMaxValueExact`, `Statistics.HasNanCount`, and `Statistics.NanCount`, and added `ColumnOrder.Ieee754TotalOrder` / `ColumnOrder.IEEE_754_TOTAL_ORDER` wired to `FileMetaData.column_orders` on `ColumnDescriptor` and `PrimitiveNode`.
- Added xxHash Split-Block Bloom Filter (`Sbbf`) writing (`WriterPropertiesBuilder.EnableBloomFilter`, `DisableBloomFilter`, `BloomFilterFpp`, `BloomFilterNdv` globally and per column), `ColumnChunkMetaData.BloomFilterOffset` and `BloomFilterLength`, and reader-side probing via `RowGroupReader.GetBloomFilter(int columnIndex)` returning `BloomFilter?` (`Contains`, `FindHash`, `ComputeHash`, `HashBytes`, `ByteSize`, `BlockCount`, `GetBitsetBytes`) including encrypted Parquet files.
- Added Page Index (`ColumnIndex`, `ColumnIndex<TValue>`, `OffsetIndex`, `PageLocation`, `BoundaryOrder`) reader inspection APIs on `ColumnChunkMetaData`, `RowGroupMetaData`, `RowGroupReader`, `FileMetaData.RowGroup(int)`, and `ParquetFileReader` (`GetColumnIndex` / `GetOffsetIndex`), including per-page min/max bounds, null pages, null/NaN counts, repetition/definition level histograms, and unencoded byte-array data bytes.
- Exposed extended `RowGroupMetaData` properties (`TotalCompressedSize`, `FileOffset`, `Ordinal`) and `ColumnChunkMetaData` properties (`DataPageOffset`, `DictionaryPageOffset`, `IndexPageOffset`, `ColumnIndexOffset`, `ColumnIndexLength`, `OffsetIndexOffset`, `OffsetIndexLength`, `EncodingStats` (`PageEncodingStats[]` / `PageType`), and `KeyValueMetadata`).
- Added encrypted canonical 3-level repeated column (`LIST` and `MAP`, including nested lists, lists of structs, and single-column `MAP` key/value projection) writing and reading on `ParquetFileWriter` and low-level `ColumnReader`.

# 0.6.1

## Highlights

- Overhauled `README.NuGet.md` and `README.md` with updated Apache Parquet specification coverage, 4-surface API overview, and latest GitHub Actions CI benchmark and memory telemetry results (`win-x64` and `linux-x64`).
- Updated `docs/benchmarks.md` with full `.NET 11.0` CI benchmark tables (`Allocated` and `NativePeak`) across all six write workloads.

# 0.6.0

## Highlights

- Enabled `BROTLI` (`Compression.Brotli`, compression levels `0..11`) and `LZ4_RAW` (`Compression.Lz4` and `Compression.Lz4Frame`) compression codecs across `WriterPropertiesBuilder`, `ParquetFileWriter`, and `ColumnChunkMetaData`.
- Added Adaptive Lossless Floating-Point (`Encoding.Alp` and `Encoding.AlpRd`) and `Encoding.RleDictionary` support across `WriterPropertiesBuilder.Encoding(...)`, native column/Arrow/Variant writers, and `ColumnChunkMetaData.Encodings`.
- Added Page CRC32 checksum writing (`WriterPropertiesBuilder.EnableWritePageChecksum` / `DisableWritePageChecksum` and `WriterProperties.WritePageChecksum`) and reader-side verification (`ReaderProperties.PageChecksumVerification`) across column, row/tuple, Variant, and Arrow readers.
- Added global native Rust allocation tracking wired to `MemoryPool.BytesAllocated`, `MaxMemory`, and `TotalBytesAllocated`, plus `NativePeak` memory metrics in `csharp.benchmark`.
- Added the Apache Parquet specification compatibility matrix (`docs/parquet-spec-compatibility.md`).

# 0.5.0

## Highlights

- Upgraded Rust `parquet`, `parquet-variant`, `parquet-variant-compute`, `parquet-variant-json`, `arrow-array`, `arrow-cast`, and `arrow-schema` crates to `60.1.0`, `Apache.Arrow` to `23.0.0`, and `ParquetSharp` test/benchmark references to `25.0.1.2`.
- Optimized native and managed writer hot paths: in-memory column page staging (`StagingStorage::Memory`) with a 64 MiB disk spill threshold, lazy `FileMetaData` serialization and parsing on `Close()`, flat-schema `schema.ToJson()` bypass, in-place file overwrite (`FileMode.OpenOrCreate` with truncation on `Flush()`/`Dispose()`), single-call contiguous primitive span writes, constant-divisor temporal loops, zero-boxing `Nullable<T>` loops, reusable native `ByteArray`/`FixedLenByteArray` scratch vectors, zero-copy `bool` slice borrowing, and direct `Apache.Arrow` primitive and binary buffer write paths.
- Expanded `csharp.benchmark` with `NullablePrimitivesWrite`, `TemporalAndUuidWrite`, and `ArrowRecordBatchWrite` workloads and fixed Linux PowerShell globbing in `.github/workflows/benchmarks.yml`.

# 0.4.0

## Highlights

- Unsealed `LogicalTypeFactory` and `LogicalWriteConverterFactory` with `virtual` mapping and converter methods, and wired custom `LogicalTypeFactory` and `LogicalWriteConverterFactory` pipelines end-to-end through `ParquetFileWriter`, `RowGroupWriter`, `ColumnWriter`, and `LogicalColumnWriter<TElement>.WriteBatch`.
- Added `ByteArray` and `FixedLenByteArray` physical write support across `ColumnDescriptor`, `LogicalTypeFactory`, `ColumnWriter<TValue>`, `LogicalColumnWriter<TElement>`, `LogicalWrite`, and `LogicalWriteConverters`, including custom converter delegates for required and optional columns.
- Updated `Column.CreateSchemaNode(LogicalTypeFactory)` and `ParquetFileWriter` column-array constructors to honor custom `LogicalTypeFactory.TryGetParquetTypes` and `GetTypesOverride` mappings.
- Aligned `DateLogicalType` default mapping with ParquetSharp (`Date` by default unless `LogicalTypeFactory.DateAsDateOnly = true`) across `ColumnDescriptor`, `LogicalTypeFactory`, `ColumnWriter.LogicalWriter()`, and `ColumnReader.LogicalReader()`, while preserving `Date`, `DateOnly`, and `DateTime` support in explicit generic and row/tuple APIs.

# 0.3.0

## Highlights

- Added buffered row group writing (`ParquetFileWriter.AppendBufferedRowGroup()` and `RowGroupWriter.Column(int i)`) with arbitrary-order column writes and live `RowGroupWriter` metrics (`NumRows`, `TotalBytesWritten`, `TotalCompressedBytes`).
- Added physical `Int96` (`PhysicalType.Int96`) column read and write support, plus `Arrow.FileReader` `INT96` timestamp coercion and `ArrowWriterProperties.WriteTimestampsAsInt96`.
- Expanded `ParquetSharpRust.Arrow` parity with `ArrowReaderProperties`, `ArrowWriterProperties` (`Builder`), `SchemaManifest` / `SchemaField` hierarchy, `LargeString`, `LargeBinary`, `StringView`, `BinaryView`, `Dictionary`, `FixedSizeBinary`, nanosecond `Timestamp`/`Time64`, and nested `List`, `LargeList`, `FixedSizeList`, `Struct`, and `Map` arrays.

# 0.2.0

## Highlights

- Added Apache Parquet `VARIANT` logical type support (`LogicalType.Variant`, `VariantLogicalType`, `VariantValue`, `RowGroupWriter.WriteVariant`, and `RowGroupReader.ReadVariant`), covering both non-shredded (`metadata` + `value`) and shredded (`metadata` + optional `value` + `typed_value` scalar, object, or list) Variant columns.
- Added `Float16` (`Half`), `Interval` (12-byte `byte[]`), and `Null` (`LogicalType.Null()`) logical type support across column, row/tuple, and Arrow APIs.

# 0.1.0

## Highlights

- First stable version of ParquetSharpRust. The NuGet package ID remains `PackageTest.a74c9e2b`; the assembly and namespace are `ParquetSharpRust`.
- .NET 8, .NET 10, and .NET 11 managed assets with bundled native libraries for Windows x64 and glibc-based Linux x64.
- Typed column reads and writes, schema and metadata inspection, and explicit nested LIST/MAP schemas.
- Flat row-object and tuple APIs, plus a flat Apache Arrow record-batch/table bridge.
- AES-GCM V1 encryption with explicit keys or caller-supplied KMS clients.
- Uncompressed, Snappy, Gzip, and Zstd output.
