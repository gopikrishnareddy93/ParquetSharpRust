# 0.11.0

## Highlights

- Replaced JSON column FFI (`psr_reader_handle_column_json`), hex binary decoding, and `object[]` value boxing in `ColumnReader` / `LogicalColumnReader` with a native binary column wire format (`psr_reader_handle_column_binary`, ABI v10), unboxed typed `ColumnReader<TValue>` buffers (contiguous `byte[]` payload + `int[]` offsets for `ByteArray` / `FixedLenByteArray`, omitting definition-level arrays when `MaxDefinitionLevel == 0`), batched `Span<TElement>` conversion in `LogicalColumnReader<TElement>.ReadBatch`, and stack-allocated `UInt128` decimal decoding in `DecimalConverter.ReadDecimal` (`#106`, `#109`). Reading a 100,000-row 6-column (`long`, `double`, `int`, `bool`, `string`, `int?`, Snappy) Parquet file is **23.7x faster** (`381.81 ms` -> `16.11 ms`, matching `ParquetSharp` C++ at `16.38 ms` / `0.98x` ratio) with **6.4x lower managed allocations** (`56.29 MiB` -> `8.77 MiB`).
- Decoupled `ScalarColumn<T>.SupportsReadCdi` from `SupportsWriteCdi` in `ParquetSharpRust.Arrow` to enable native Arrow C Data Interface (`psr_reader_read_arrow_batch`) reads for `Decimal32`, `Decimal64`, `Decimal128`, and `Decimal256` alongside `FixedSizeBinary` without falling back to the managed column-by-column builder path, while preserving zero-allocation span-based 96-bit `System.Decimal` overflow validation when `precision == 29` (`#107`, `#110`). Reading a 100,000-row Snappy table (`string`, `int64`, `double`, `Decimal(29, 10)`) via `Arrow.FileReader.GetRecordBatchReader()` is **6.64x faster** (`72.80 ms` -> `10.97 ms`, and **~163x faster** than the pre-`#106` `1,790 ms` baseline) with **99.89% (~910x) lower managed allocations** (`42.96 MB` -> `48.3 KB`).
- Added a precomputed `MaxMagnitudeBeforeMultiply` lookup table and span-based `WriteBigEndian` / `WriteBigEndianFast` encoding in `DecimalConverter`, added a contiguous `FIXED_LEN_BYTE_ARRAY` fast-path for `LogicalColumnWriter<decimal?>` and 65,536-row pooled staging in `LogicalColumnWriter<TElement>`, removed per-element boxing and `BigInteger` allocations in `LogicalWrite<TLogical, TPhysical>.ConvertBatch` / `LogicalWriteConverters`, eliminated 4-byte length prefixes for `FixedLenByteArray` in `WriteBatchConverted<TPhysical>`, and pooled native `ByteBuffer` blocks (`128 KB`) across batches (`#108`, `#111`). Writing 100,000 rows of `Decimal(29, 10)` is **1.51x faster** (`11.84 ms` -> `7.85 ms`) for required columns and **2.16x faster** (`17.08 ms` -> `7.90 ms`) for nullable `Decimal?(29, 10)`, while custom `LogicalWriteConverterFactory` batch writes are **1.27x faster** (`19.43 ms` -> `15.24 ms`) with **99.9% lower writer allocations** (`2.75 MB` -> `3.0 KB`) for strings and **3.02x faster** (`23.58 ms` -> `7.82 ms`) with **99.97% lower writer allocations** (`11.45 MB` -> `3.5 KB`) for `Decimal(29, 10)`.
- Enabled Native AOT and ILLink trimming support (`<IsAotCompatible>true</IsAotCompatible>`, `<IsTrimmable>true</IsTrimmable>`, `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`, `<EnableAotAnalyzer>true</EnableAotAnalyzer>`, and `<TrimmerSingleWarn>false</TrimmerSingleWarn>`) in `ParquetSharpRust.csproj` across `net8.0`, `net10.0`, and `net11.0` (`#73`). Replaced reflection-based `MakeGenericType` / `MakeGenericMethod` dispatch across all scalar and `Nullable<T>` column types in `ColumnDescriptor`, `SchemaDescriptor`, `LogicalColumnReader`, `LogicalColumnWriter`, and `NestedValue` with static type switches, annotated dynamic expression-tree APIs in `ParquetSharpRust.RowOriented` and `Nested<T>` hierarchy dispatch with `[RequiresDynamicCode]` / `[DynamicallyAccessedMembers]`, and added `dotnet publish -p:PublishAot=true` verification on both Windows x64 and Linux x64 in `test_package.ps1`, `build_windows.ps1`, and `build_unix.sh`.
- Migrated all 55 generated P/Invoke declarations in `csharp/Interop/Generated/NativeMethods.cs` from `[DllImport]` to `[LibraryImport]` source-generated marshalling (`library-import` in `csharp/Interop/Generation/generate.rsp`) and applied `[SuppressGCTransition]` to lightweight non-blocking native probes (`psr_abi_version`, `psr_memory_bytes_allocated`, `psr_memory_max_bytes_allocated`, `psr_memory_total_bytes_allocated`, `psr_memory_reset_max`, `psr_writer_in_progress_rows`, `psr_writer_estimated_in_progress_bytes`, `psr_writer_estimated_memory_bytes`, `psr_writer_row_group_metadata_Summary`, and `psr_writer_column_metadata_summary`) (`#74`).
- Adopted `System.Text.Json` compile-time source generation (`ParquetJsonSerializerContext` with `ParquetJsonSerializerContext.Indented` and `ParquetJsonSerializerContext.Compact`) across `ParquetFileInspectionReport.ToJson`, `ParquetTuningReport.ToJson`, and `CryptoFactory` KMS metadata serialization (`#75`), eliminating runtime reflection in JSON serialization paths.
- Upgraded `LangVersion` to `latest` (C# 14) across all C# projects, added allocation-free `ReadOnlySpan<T>` overloads to `ParquetFileWriter`, `Column.CreateSchemaNode`, `Schema.GroupNode`, `Schema.ColumnPath`, `WriterPropertiesBuilder.SortingColumns`, `Arrow.FileReader.GetRecordBatchReader`, and `RowOriented.ParquetRowWriter<TTuple>.WriteRows`, and adopted `[InlineArray]` stack buffers (`Decimal128Bytes` and `IntervalBytes`) in `DecimalConverter` and `LogicalRead` (`#78`).
- Hardened native FFI binaries (`parquet_sharp_rust_ffi.dll` on Windows x64 and `libparquet_sharp_rust_ffi.so` on Linux x64) with Intel CET Shadow Stack (`CETCOMPAT`), Control Flow Guard (`ControlFlowGuard` / `-C control-flow-guard=checks`), `HIGHENTROPYVA`, `DYNAMICBASE`, and `NXCOMPAT` on Windows and full RELRO (`GNU_RELRO` + `BIND_NOW` via `-C link-arg=-Wl,-z,relro,-z,now`) on Linux, verified automatically in `verify_native_dependencies.ps1` and `verify_linux_dependencies.sh` (`#79`).
- Updated the NuGet `<PackageId>` to `ParquetSharpRust`, and updated `docs/benchmarks.md`, `README.md`, `README.NuGet.md`, `docs/api/**`, `skills/parquetsharprust/SKILL.md`, and `llms.txt` with `.NET 11.0` (`0.11.0`) Windows x64 and Linux x64 benchmark tables, reader/writer hot-path benchmarks, Native AOT and trimming guidance, `ReadOnlySpan<T>` API reference entries, and binary hardening documentation (`#77`).

# 0.10.0

## Highlights

- Upgraded Rust `parquet`, `parquet-variant`, `parquet-variant-compute`, `parquet-variant-json`, `arrow-array`, `arrow-cast`, and `arrow-schema` crates to `60.2.0` (`#90`).
- Replaced whole-file managed `byte[]` buffering in `ParquetFileReader` with a stateful native Rust `ReaderHandle` (`ParquetFileReaderState`) and 64-bit streaming `ChunkReader` (`FileSource` using positional OS reads, `BytesSource`, `CallbackSource`, and `TailCachedSource`) supporting files larger than `2 GiB`, single-read footer/metadata parsing (`<= 64 KiB` tail cache), and custom `ReaderProperties.FooterReadSize` / Thrift size limits (`#71`). Opening a 100k-row 5-column file by path is **3.5x–5.1x faster** with **99.0% lower managed allocations** (`2.50 MB` -> `24.2 KB`) and **96.7% lower native peak memory** (`2.49 MB` -> `81.4 KB`).
- Added an Apache Arrow C Data Interface (`FFI_ArrowArray` / `FFI_ArrowSchema`) zero-copy bridge (`psr_writer_write_arrow_column`, `psr_reader_read_arrow_batch`, `psr_arrow_release`, ABI v9) with stack-pinned zero-allocation export for flat 2-buffer and 3-buffer columns in `Arrow.FileWriter` and native `ParquetRecordBatchReaderBuilder` batch decoding in `Arrow.FileReader`, plus elimination of intermediate `.ToArray()` allocations in `csharp/Arrow/` (`#69`). `ArrowRecordBatchWrite` (`100,000` rows, Snappy) is **~27–31% faster** end-to-end (`write_batch` steady state **1.28x faster** with **`0 B` managed allocations** during `write_batch` and `close`, and **-56.1%** total warm managed allocations: `13.38 KB` -> `5.87 KB`).
- Enforced `SafeHandle` reference counting (`DangerousAddRef` / `DangerousRelease`) across all `ParquetFileWriter` FFI entry/exit scopes (`Enter`/`Exit`) so concurrent `Dispose()` defers native `psr_writer_free` and stream teardown until in-flight FFI calls finish, and raised the `NativeManagedOutputStream` per-callback write span ceiling from `64 KiB` to `64 MiB` (`#72`).
- Replaced per-column `GCHandle.Alloc` arrays and `UTF8Encoding.GetBytes` heap allocations in `WriterHandle.Create` and `EncryptionInterop` with single-pin contiguous UTF-8 byte arenas (`16 KiB` `stackalloc` fast path with `ArrayPool<byte>.Shared` fallback, and `CryptographicOperations.ZeroMemory` on encryption arena disposal) (`#80`), reducing warm writer creation allocations by **10–12%** across all column-oriented workloads.
- Added petabyte-scale quantized `GC.AddMemoryPressure` / `GC.RemoveMemoryPressure` tracking (`NativeMemoryPressure`: `16 MiB` floor, `64 MiB` step quantum, cross-row-group high-watermark retention, zero-FFI byte accounting in `WriteBatch` / `WriteVariant`, and idempotent release on `Close`/`Dispose`/`ReleaseHandle`) (`#76`), and raised Rust column staging limits to **`256 MiB` per column** (`IN_MEMORY_SPILL_THRESHOLD_BYTES`) with a **`1 GiB` per-row-group aggregate cap** (`MAX_ROW_GROUP_IN_MEMORY_STAGING_BYTES`) (`#69`).
- Enabled `#![deny(clippy::undocumented_unsafe_blocks)]` alongside `#![forbid(unsafe_op_in_unsafe_fn)]` across `rust/src/`, documented all `unsafe` blocks with `// SAFETY:` invariants, added adversarial FFI boundary/fuzz/panic-recovery/leak tests, and added a nightly Rust Miri CI job in `.github/workflows/build.yml` (`#68`).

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

- First stable version of ParquetSharpRust (`ParquetSharpRust` assembly and namespace).
- .NET 8, .NET 10, and .NET 11 managed assets with bundled native libraries for Windows x64 and glibc-based Linux x64.
- Typed column reads and writes, schema and metadata inspection, and explicit nested LIST/MAP schemas.
- Flat row-object and tuple APIs, plus a flat Apache Arrow record-batch/table bridge.
- AES-GCM V1 encryption with explicit keys or caller-supplied KMS clients.
- Uncompressed, Snappy, Gzip, and Zstd output.
