# Changelog

## [0.12.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.12.0) - (2026-12-29)

[Full Changelog](https://github.com/gopikrishnareddy93/ParquetSharpRust/compare/0.11.1...0.12.0)

### Enhancements

* feat(io): add cooperative `CancellationToken` support for native reads, writes, Arrow batches, and inspection while retaining existing managed signatures ([#86](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/86)) in [#120](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/120)
* feat(packaging): bundle `win-arm64`, `linux-arm64`, `linux-musl-x64`, `linux-musl-arm64`, and `osx-arm64` alongside `win-x64` and `linux-x64` in one NuGet package ([#83](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/83), [#84](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/84)) in [#121](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/121)
* feat(diagnostics): publish detached Windows PDBs, Linux debug files, and macOS dSYM bundles separately from the managed `.snupkg` ([#85](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/85)) in [#121](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/121)

### Documentation updates

* docs(release): document cancellation behavior, runtime and symbol package layout, and update the NuGet, Rust crate, and embedded skill to `0.12.0` ([#82](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/82))

### Miscellaneous

* chore(deps): update the Rust Arrow and Parquet crates to `60.3.0` in [#122](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/122)

## [0.11.1](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.11.1) - (2026-12-04)

[Full Changelog](https://github.com/gopikrishnareddy93/ParquetSharpRust/compare/0.11.0...0.11.1)

### Documentation updates

* docs: add project logo (`docs/images/logo.png`) to `README.md`, embed `icon.png` (`docs/images/icon.png`) as the NuGet `<PackageIcon>`, and verify package icon metadata in `test_package.ps1`

## [0.11.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.11.0) - (2026-12-03)

[Full Changelog](https://github.com/gopikrishnareddy93/ParquetSharpRust/compare/0.10.0...0.11.0)

### Breaking changes

* Annotate reflection-based dynamic expression-tree APIs in `ParquetSharpRust.RowOriented` (`ParquetRowReader`, `ParquetRowWriter`) and `Nested<T>` with `[RequiresDynamicCode]` and `[DynamicallyAccessedMembers]` (prefer explicit delegate overloads under Native AOT) ([#73](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/73)) in [#104](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/104)

### Enhancements

* feat(aot): enable Native AOT and ILLink trimming (`IsAotCompatible` and `IsTrimmable`) across `net8.0`, `net10.0`, and `net11.0`, replacing reflection-based scalar and `Nullable<T>` dispatch with static type switches and verifying Native AOT publish in `csharp.smoketest` ([#73](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/73)) in [#104](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/104)
* feat(csharp): upgrade `LangVersion` to `latest` (C# 14), add allocation-free `ReadOnlySpan<T>` overloads (`ParquetFileWriter`, `Column.CreateSchemaNode`, `Schema.GroupNode`, `Schema.ColumnPath`, `WriterPropertiesBuilder.SortingColumns`, `Arrow.FileReader.GetRecordBatchReader`, `RowOriented.ParquetRowWriter<TTuple>.WriteRows`), and adopt `[InlineArray]` buffers ([#78](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/78)) in [#103](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/103)
* security(native): harden native binaries with Intel CET Shadow Stack (`CETCOMPAT`), Control Flow Guard (`ControlFlowGuard`), `HIGHENTROPYVA`, `DYNAMICBASE`, and `NXCOMPAT` on Windows x64 and full RELRO (`GNU_RELRO` + `BIND_NOW`) on Linux x64 ([#79](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/79)) in [#100](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/100)

### Performance improvements

* perf(writer): add direct contiguous buffer fast-path for `Decimal` column writes and `ArrayPool<T>` pooled batch staging for custom `LogicalWriteConverterFactory` converters ([#108](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/108)) in [#111](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/111)
* perf(arrow): support `Decimal` (`Decimal128` / `Decimal256`) and `FixedSizeBinary` columns in the native Arrow C Data Interface `FileReader` ([#107](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/107)) in [#110](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/110)
* perf(reader): replace JSON column FFI transport and `object[]` boxing with binary buffers, unboxed `ColumnReader<TValue>` buffers, and batched `Span<TElement>` logical reader conversions ([#106](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/106)) in [#109](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/109)
* perf(json): add `ParquetJsonSerializerContext` (`Indented` and `Compact`) for compile-time `System.Text.Json` source generation across schema, metadata, `ParquetFileInspectionReport.ToJson`, `ParquetTuningReport.ToJson`, and `CryptoFactory` KMS metadata serialization ([#75](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/75)) in [#102](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/102)
* perf(interop): migrate `NativeMethods` from `[DllImport]` to source-generated `[LibraryImport]` marshalling and apply `[SuppressGCTransition]` to lightweight non-blocking native telemetry and metadata probes ([#74](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/74)) in [#101](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/101)

### Documentation updates

* docs: update NuGet package ID to `ParquetSharpRust`, add open-source community health files, and refresh `0.11.0` documentation, API references, and `.NET 11.0` Windows x64 and Linux x64 benchmark reports ([#77](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/77)) in [#105](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/105)

## [0.10.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.10.0) - (2026-12-02)

[Full Changelog](https://github.com/gopikrishnareddy93/ParquetSharpRust/compare/0.9.0...0.10.0)

### Enhancements

* feat(arrow): add Apache Arrow C Data Interface zero-copy bridge for `Arrow.FileWriter` and `Arrow.FileReader` and raise in-memory column staging thresholds to `256 MiB` per column and `1 GiB` per row group before spilling ([#69](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/69)) in [#95](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/95)
* feat(interop): enforce `SafeHandle` reference counting across all writer FFI calls and raise the managed stream callback write chunk ceiling to `64 MiB` ([#72](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/72)) in [#94](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/94)
* feat(reader): replace whole-file managed `byte[]` buffering in `ParquetFileReader` with a streaming 64-bit native `ReaderHandle` (`ChunkReader`), single-read footer/metadata parsing, and custom `ReaderProperties.FooterReadSize` and Thrift size limits in [#93](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/93)
* chore(ffi): enforce `#![forbid(unsafe_op_in_unsafe_fn)]` and `#![deny(clippy::undocumented_unsafe_blocks)]`, document native `unsafe` invariants, and add FFI fuzz and Miri CI checks ([#68](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/68)) in [#92](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/92)

### Performance improvements

* perf(memory): integrate petabyte-scale quantized `GC.AddMemoryPressure` / `GC.RemoveMemoryPressure` tracking for native writer staging ([#76](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/76)) in [#97](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/97)
* perf(interop): replace per-column `GCHandle.Alloc` string allocations during writer and encryption initialization with contiguous single-pin UTF-8 byte arenas (`CryptographicOperations.ZeroMemory` on encryption arena disposal) ([#80](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/80)) in [#96](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/96)
* perf(deps): upgrade Rust `parquet`, `parquet-variant`, and `arrow` crates to `60.2.0` in [#91](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/91)

### Documentation updates

* docs(benchmarks): update `win-x64` and `linux-x64` BenchmarkDotNet results in [#99](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/99)
* docs: update documentation and bump version to `0.10.0` in [#98](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/98)

### Miscellaneous

* ci: optimize GitHub Actions workflows in [#88](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/88)
* chore(deps): bump `actions/checkout` from 4 to 7 in [#87](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/87)

## [0.9.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.9.0) - (2026-11-23)

[Full Changelog](https://github.com/gopikrishnareddy93/ParquetSharpRust/compare/0.8.0...0.9.0)

### Enhancements

* feat(package): ship embedded AI agent skill (`skills/parquetsharprust/SKILL.md`) and `llms.txt` documentation index in NuGet package in [#66](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/66)
* feat(telemetry): expose live writer/reader metrics (`InProgressRows`, `EstimatedInProgressBytes`, `EstimatedMemoryBytes`, `WriterMetricsSnapshot`, `ReaderMetricsSnapshot`), Rust memory estimates, and `System.Diagnostics.Metrics` instrumentation (`ParquetSharpRustTelemetry.MeterName`) in [#65](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/65)
* feat(advisor): add `ParquetTuningAdvisor` (`Analyze`, `AnalyzeSample`), `ParquetTuningReport` (`ApplyTo`, `ToCSharpBuilderCode`, `ToJson`), `TuningRecommendation`, and deterministic tuning rules `PSR_TUNE_001`–`PSR_TUNE_007` in [#64](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/64)
* feat(diagnostics): add `ParquetInspector` (`Inspect` overloads and `FileMetaData.Inspect`) and structured JSON-serializable report models (`ParquetFileInspectionReport`, `RowGroupSummary`, `ColumnInspectionSummary`) in [#63](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/63)

### Bug fixes

* test: isolate managed memory pool collection from parallel xUnit runs in [#50](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/50)

### Documentation updates

* docs: update documentation and bump version to `0.9.0` in [#67](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/67)
* docs(agents): add `AGENTS.md`, `.github/copilot-instructions.md`, and scoped FFI/C# agent instructions in [#62](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/62)

### Miscellaneous

* Bump `clangsharppinvokegenerator` from 21.1.8.4 to 23.1.5 in [#60](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/60)
* Bump minor-and-patch dependencies and GitHub Actions (`actions/upload-artifact`, `softprops/action-gh-release`, `actions/cache`, `actions/setup-dotnet`, `actions/download-artifact`) in [#53](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/53), [#54](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/54), [#55](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/55), [#56](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/56), [#57](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/57), [#58](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/58), [#59](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/59)
* chore(deps): add Dependabot version updates configuration in [#52](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/52)
* Designate repository code owner in [#48](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/48)

## [0.8.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.8.0) - (2026-11-23)

[Full Changelog](https://github.com/gopikrishnareddy93/ParquetSharpRust/compare/0.7.0...0.8.0)

### Enhancements

* Support Parquet 2.11.0 `GEOMETRY` and `GEOGRAPHY` logical types (`GeometryLogicalType`, `GeographyLogicalType`, `EdgeInterpolationAlgorithm`) and ISO WKB `GeospatialStatistics` (`BoundingBox`) on `ColumnChunkMetaData.GeospatialStatistics` in [#47](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/47)
* Support Parquet 2.14.0 `FILE` logical type annotation (`LogicalType.File()`, `FileLogicalType`) on group nodes in [#45](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/45)

### Documentation updates

* docs: update documentation and bump version to `0.8.0` in [#46](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/46)

## [0.7.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.7.0) - (2026-11-22)

[Full Changelog](https://github.com/gopikrishnareddy93/ParquetSharpRust/compare/0.6.1...0.7.0)

### Enhancements

* Implement `SizeStatistics`, `SetSizeStatisticsLevel`, `SetMaxStatisticsSize`, exact min/max and NaN statistics flags (`IsMinValueExact`, `IsMaxValueExact`, `HasNanCount`, `NanCount`), and `ColumnOrder.Ieee754TotalOrder` (`IEEE_754_TOTAL_ORDER`) in [#37](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/37)
* Support xxHash Split-Block Bloom Filter (`Sbbf`) writing (`EnableBloomFilter`, `DisableBloomFilter`, `BloomFilterFpp`, `BloomFilterNdv`) and reader inspection/probing (`RowGroupReader.GetBloomFilter`) in [#36](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/36)
* Expose Page Index (`ColumnIndex`, `ColumnIndex<TValue>`, `OffsetIndex`, `PageLocation`, `BoundaryOrder`) reader inspection APIs in [#35](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/35)
* Expose extended `RowGroupMetaData` and `ColumnChunkMetaData` fields and support encrypted canonical 3-level repeated column (`LIST` and `MAP`) reads and writes in [#34](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/34)

### Documentation updates

* docs: update documentation and bump version to `0.7.0` in [#38](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/38)

## [0.6.1](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.6.1) - (2026-11-19)

[Full Changelog](https://github.com/gopikrishnareddy93/ParquetSharpRust/compare/0.6.0...0.6.1)

### Documentation updates

* docs: overhaul `README.md`, `README.NuGet.md`, and `docs/benchmarks.md` with `.NET 11.0` CI benchmark and memory telemetry results (`v0.6.1`) in [#33](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/33)

## [0.6.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.6.0) - (2026-11-16)

[Full Changelog](https://github.com/gopikrishnareddy93/ParquetSharpRust/compare/0.5.0...0.6.0)

### Enhancements

* Support Page CRC32 checksum writing (`EnableWritePageChecksum` / `DisableWritePageChecksum`) and reader verification (`PageChecksumVerification`) ([#19](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/19)) in [#28](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/28)
* Enable `BROTLI` (`Compression.Brotli`) and `LZ4_RAW` (`Compression.Lz4` and `Compression.Lz4Frame`) compression codecs in [#27](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/27)
* Support Adaptive Lossless Floating-Point (`Encoding.Alp` and `Encoding.AlpRd`) and `Encoding.RleDictionary` encodings on write and metadata inspection in [#26](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/26)
* Add global native Rust `MemoryPool` tracking (`BytesAllocated`, `MaxMemory`, `TotalBytesAllocated`), `NativePeak` benchmark metric, and streaming managed I/O in [#14](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/14)

### Documentation updates

* docs: add Apache Parquet specification compatibility matrix (`docs/parquet-spec-compatibility.md`) in [#25](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/25)
* chore: bump NuGet and crate version to `0.6.0` in [#29](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/29)

## [0.5.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.5.0) - (2026-11-13)

[Full Changelog](https://github.com/gopikrishnareddy93/ParquetSharpRust/compare/0.4.0...0.5.0)

### Performance improvements

* perf: upgrade Rust `parquet`, `parquet-variant`, and `arrow` crates to `60.1.0`, optimize native and managed write paths (in-memory page staging with 64 MiB spill threshold, lazy `FileMetaData` parsing, contiguous primitive span writes, direct `Apache.Arrow` buffer writes), and expand CI benchmarks (`v0.5.0`) in [#13](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/13)

## [0.4.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.4.0) - (2026-11-12)

[Full Changelog](https://github.com/gopikrishnareddy93/ParquetSharpRust/compare/0.3.0...0.4.0)

### Enhancements

* Support custom `LogicalTypeFactory` and `LogicalWriteConverterFactory` pipelines and `ByteArray` / `FixedLenByteArray` physical write converters across `ParquetFileWriter`, `RowGroupWriter`, `ColumnWriter`, and `LogicalColumnWriter` in [#12](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/12)

### Miscellaneous

* Speed up Windows CI builds and split benchmarks into a standalone workflow in [#11](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/11)
* Avoid duplicate CI builds in [#10](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/10)

## [0.3.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.3.0) - (2026-11-11)

[Full Changelog](https://github.com/gopikrishnareddy93/ParquetSharpRust/compare/0.2.0...0.3.0)

### Enhancements

* Complete Apache Arrow parity (`ArrowReaderProperties`, `ArrowWriterProperties`, `SchemaManifest`, `LargeString`, `LargeBinary`, `StringView`, `BinaryView`, `Dictionary`, `FixedSizeBinary`, and nested `List`, `LargeList`, `FixedSizeList`, `Struct`, and `Map` arrays), buffered `RowGroupWriter` (`AppendBufferedRowGroup`), and physical `Int96` read/write support + overhaul API documentation in [#9](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/9)

### Miscellaneous

* Fixed formatting issues in [#8](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/8)

## [0.2.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.2.0) - (2026-11-11)

[Full Changelog](https://github.com/gopikrishnareddy93/ParquetSharpRust/compare/0.1.0...0.2.0)

### Enhancements

* Add Apache Parquet `VARIANT` logical type encoding support (`LogicalType.Variant`, `VariantLogicalType`, `VariantValue`, `RowGroupWriter.WriteVariant`, and `RowGroupReader.ReadVariant`), covering non-shredded and shredded Variant columns in [#7](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/7)
* Add `Float16` (`Half`), `Interval` (12-byte `byte[]`), and `Null` (`LogicalType.Null()`) logical type support across column, row/tuple, and Arrow APIs in [#6](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/6)

## [0.1.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/0.1.0) - (2026-11-10)

### Enhancements

* Add versioned release notes to the publishing workflow in [#5](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/5)
* Adopt .NET 11 GA and improve NuGet documentation (`net8.0`, `net10.0`, `net11.0`) in [#4](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/4)
* Added .NET 11 support in [#3](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/3)
* Initial stable release of `ParquetSharpRust` (`ParquetFileReader`, `ParquetFileWriter`, `RowGroupReader`, `RowGroupWriter`, `ColumnReader`, `ColumnWriter`, `LogicalColumnReader`, `LogicalColumnWriter`, `ParquetRowReader`, `ParquetRowWriter`, `Arrow.FileReader`, `Arrow.FileWriter`, AES-GCM V1 Modular Encryption, and bundled `win-x64` / `linux-x64` native libraries) in [#1](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/1), [#2](https://github.com/gopikrishnareddy93/ParquetSharpRust/pull/2)
