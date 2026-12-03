# ParquetSharpRust

[![Build and package](https://github.com/gopikrishnareddy93/ParquetSharpRust/actions/workflows/build.yml/badge.svg)](https://github.com/gopikrishnareddy93/ParquetSharpRust/actions/workflows/build.yml)

## Introduction

**ParquetSharpRust** is the most feature-rich, high-performance, and memory-safe Apache Parquet library for .NET—bringing the official Apache Parquet Rust engine ([`parquet`](https://crates.io/crates/parquet) crate `60.2.0`) to .NET behind the ergonomic C# API design pioneered by [ParquetSharp](https://github.com/G-Research/ParquetSharp).

Under the hood, ParquetSharpRust bridges C# to a thin, memory-safe Rust C ABI / FFI layer, letting .NET applications tap directly into the Rust Parquet engine without a C++ build toolchain. Out of the box, it delivers **near-100% Apache Parquet specification parity (`v2.14.0+`)**:

- **All 8 physical types & 19 logical types:** `BOOLEAN`, `INT32`, `INT64`, `INT96`, `FLOAT`, `DOUBLE`, `BYTE_ARRAY`, and `FIXED_LEN_BYTE_ARRAY`, plus `STRING` (`UTF8`), `MAP`, `LIST`, `ENUM`, `DECIMAL` (binary & integer storage), `DATE`, `TIME`, `TIMESTAMP` (`MILLIS`/`MICROS`/`NANOS`), `INTERVAL`, signed/unsigned `INTEGER` (`8`/`16`/`32`/`64`-bit), `NULL`, `JSON`, `BSON`, `UUID`, `FLOAT16` (`Half`), unshredded/shredded Parquet `VARIANT` (`VariantValue`), `GEOMETRY` & `GEOGRAPHY` (`GeospatialStatistics`), and `FILE` (`FileLogicalType`).
- **Modern encodings & pure-Rust codecs:** `PLAIN`, `RLE_DICTIONARY` / `PLAIN_DICTIONARY`, `RLE`, `DELTA_BINARY_PACKED`, `DELTA_LENGTH_BYTE_ARRAY`, `DELTA_BYTE_ARRAY`, `BYTE_STREAM_SPLIT`, and `ALP` / `ALP_RD` (Adaptive Lossless Floating-Point), paired with bundled `Uncompressed`, `Snappy`, `Gzip`, `Brotli`, `Zstd`, and `LZ4_RAW` (`Lz4` / `Lz4Frame`) compression codecs.
- **Full Apache Arrow & row-oriented bridges:** Zero-intermediate-array `Apache.Arrow` `RecordBatch` / `Table` reads and writes (including nested `List`, `LargeList`, `FixedSizeList`, `Struct`, `Map`, `Dictionary`, `LargeString`/`LargeBinary`, `StringView`/`BinaryView`, `FixedSizeBinary`, nanosecond timestamps/times, and `INT96` coercion), plus `[MapToColumn]` POCO/struct and tuple mapping.
- **Data integrity, indexing & modular encryption:** Buffered and sequential row groups, schema/file/row-group/column-chunk/crypto metadata, typed `Statistics<TValue>` (with exactness flags and `NanCount`), `SizeStatistics` (unencoded byte-array data bytes and repetition/definition level histograms), `GeospatialStatistics` (2D/Z/M/ZM `BoundingBox` and ISO WKB geometry type codes), global and per-column Page Index writing and reader inspection (`ColumnIndex` / `OffsetIndex`), xxHash Split-Block Bloom filter writing and reader probing (`BloomFilter`), Page CRC32 checksum writing and verification, and Parquet Modular Encryption (`AES_GCM_V1` with explicit keys or `IKmsClient`, including encrypted repeated `LIST`/`MAP` columns).
- **AI agent readiness, diagnostics, Native AOT & binary hardening:** Built-in `ParquetInspector` (`ParquetFileInspectionReport` and `FileMetaData.Inspect(...)`), deterministic `ParquetTuningAdvisor` (`PSR_TUNE_001`–`PSR_TUNE_007` across `TuningGoal` presets with `.ApplyTo(...)` and `.ToCSharpBuilderCode()`), live writer/reader telemetry (`InProgressRows`, `EstimatedInProgressBytes`, `EstimatedMemoryBytes`, `GetMetricsSnapshot()`, and `System.Diagnostics.Metrics` `Meter("ParquetSharpRust")`), Native AOT & ILLink trimming support (`IsAotCompatible`, `IsTrimmable`, `[LibraryImport]` + `[SuppressGCTransition]`, `System.Text.Json` source generation via `ParquetJsonSerializerContext`), Windows 11 CET/CFG and Linux full RELRO binary hardening, plus an embedded agent skill (`skills/parquetsharprust/SKILL.md`) and `llms.txt` packed in the NuGet package.

ParquetSharpRust is an independently developed library that builds on ParquetSharp's API design and the Rust Parquet ecosystem. For detailed specification coverage and API-level parity with ParquetSharp, see the [Apache Parquet specification compatibility matrix](docs/parquet-spec-compatibility.md), the [API reference](docs/api), and [Major Differences from ParquetSharp](#major-differences-from-parquetsharp).

Supported platforms in the current NuGet package (`win-x64` and glibc `linux-x64`):

| Chip | Linux | Windows | macOS |
|:---|:---:|:---:|:---:|
| x64 | ✓ | ✓ | ✗ |
| arm64 | ✗ | ✗ | ✗ |

Managed assets target **.NET 8, .NET 10, and .NET 11**. Support for additional platforms and architectures is planned for future releases.

## Why ParquetSharpRust?

.NET developers have historically chosen between [ParquetSharp](https://github.com/G-Research/ParquetSharp) (backed by Apache Parquet C++) and [Parquet.Net](https://github.com/aloneguid/parquet-dotnet) (pure managed C#). ParquetSharpRust combines the best of both worlds—retaining ParquetSharp's clean physical/logical column reader and writer design while replacing the C++ native layer with the official Rust [`parquet` crate](https://crates.io/crates/parquet) that powers [Apache DataFusion](https://datafusion.apache.org/) and [Polars](https://docs.pola.rs/):

- **Near-100% Parquet specification coverage & first-mover format features:** New Parquet format capabilities land in the Rust `parquet` crate first and are exposed directly in ParquetSharpRust, including **unshredded and shredded `VARIANT` (v1)**, **`GEOMETRY` & `GEOGRAPHY` with `GeospatialStatistics`**, **Parquet 2.14 `FILE` group annotations**, **`ALP` & `ALP_RD` floating-point encodings**, **`FLOAT16` (`Half`)**, **`BROTLI` & `LZ4_RAW` codecs**, **xxHash Split-Block Bloom filters**, **Page Index writing & reader inspection (`ColumnIndex` / `OffsetIndex`)**, **`SizeStatistics` & exact/NaN statistics**, **Page CRC32 checksums**, and **AES-GCM V1 modular encryption**.
- **Top-tier write throughput & minimal memory footprint:** Zero-boxing generic conversion loops, pinned contiguous primitive spans, Arrow C Data Interface zero-copy `RecordBatch` I/O, single-pin `16 KiB` UTF-8 interop arenas, in-memory column page staging (`256 MiB` per-column / `1 GiB` per-row-group disk spill threshold), and type-based dictionary defaults deliver **up to 2–9x faster writes** than ParquetSharp (C++) across numeric, decimal, temporal, string/binary, and Arrow workloads while keeping warm managed GC allocations at **~5.6–11.7 KB/op** and native peak memory **1.5–3x lower** than C++.
- **Memory safety & observable native resource lifetimes:** Rust's ownership model eliminates C/C++ memory-safety classes of bugs across complex nested encodings and compression codecs. Native handles are wrapped in deterministic `IDisposable` .NET objects, and both managed rental buffers and live Rust heap allocations are observable through `MemoryPool` (`BytesAllocated`, `MaxMemory`, `NativeBytesAllocated`, and `NativeMaxMemory`), alongside live writer/reader metrics (`GetMetricsSnapshot()`, `InProgressRows`, `EstimatedInProgressBytes`, `EstimatedMemoryBytes`, and `ParquetSharpRustTelemetry.MeterName`).
- **Closed-loop AI agent diagnostics & tuning:** `ParquetInspector` summarizes file schemas, row-group distributions, column encodings, compression ratios, statistics, Page Indexes, and Bloom filters into a compact, privacy-safe report (`ParquetFileInspectionReport`). `ParquetTuningAdvisor` evaluates inspection reports or `Apache.Arrow.RecordBatch` samples against rules `PSR_TUNE_001`–`PSR_TUNE_007` and emits actionable `TuningRecommendation` items that can be applied directly to `WriterPropertiesBuilder` and `ReaderProperties` or rendered as C# builder code.

## Quickstart

The examples below use the NuGet package and do not require a source checkout or Rust toolchain.

The following examples write and then read a Parquet file with three columns representing a timeseries of object-value pairs. They use the low-level API for native .NET types. An [Arrow integration API](docs/api/Arrow/README.md) is also available.

### 1. Initialize a new project

Create a console application in any working directory:

```shell
dotnet new console -n ParquetExample
cd ParquetExample
```

The project contains a `Program.cs` file for the examples below.

### 2. Install ParquetSharpRust

Install the package from nuget.org:

```shell
dotnet add package PackageTest.a74c9e2b
```

The package bundles the native libraries for supported platforms. Its package ID is `PackageTest.a74c9e2b`, while the assembly and namespace are `ParquetSharpRust`. See the [package README](README.NuGet.md) for platform requirements and [Building](#building) for source builds.

### 3. Write a Parquet File

This example writes three columns: `Timestamp`, `ObjectId`, and `Value`.

Update `Program.cs` with:

```csharp
using System;
using ParquetSharpRust;

class Program
{
    static void Main()
    {
        var timestamps = new DateTime[] { DateTime.Now, DateTime.Now.AddMinutes(1) };
        var objectIds = new int[] { 1, 2 };
        var values = new float[] { 1.23f, 4.56f };

        var columns = new Column[]
        {
            new Column<DateTime>("Timestamp"),
            new Column<int>("ObjectId"),
            new Column<float>("Value")
        };

        using var file = new ParquetFileWriter("float_timeseries.parquet", columns);
        using var rowGroup = file.AppendRowGroup();

        using (var timestampWriter = rowGroup.NextColumn().LogicalWriter<DateTime>())
        {
            timestampWriter.WriteBatch(timestamps);
        }
        using (var objectIdWriter = rowGroup.NextColumn().LogicalWriter<int>())
        {
            objectIdWriter.WriteBatch(objectIds);
        }
        using (var valueWriter = rowGroup.NextColumn().LogicalWriter<float>())
        {
            valueWriter.WriteBatch(values);
        }

        file.Close();
        Console.WriteLine("Parquet file written successfully!");
    }
}
```

Run the program:

```powershell
dotnet run
```

Expected output:

```text
Parquet file written successfully!
```

### 4. Read a Parquet File

After writing the file, replace `Program.cs` with:

```csharp
using System;
using ParquetSharpRust;

class Program
{
    static void Main()
    {
        using var file = new ParquetFileReader("float_timeseries.parquet");

        for (int rowGroup = 0; rowGroup < file.FileMetaData.NumRowGroups; ++rowGroup)
        {
            using var rowGroupReader = file.RowGroup(rowGroup);
            var groupNumRows = checked((int)rowGroupReader.MetaData.NumRows);

            var groupTimestamps = rowGroupReader.Column(0).LogicalReader<DateTime>().ReadAll(groupNumRows);
            var groupObjectIds = rowGroupReader.Column(1).LogicalReader<int>().ReadAll(groupNumRows);
            var groupValues = rowGroupReader.Column(2).LogicalReader<float>().ReadAll(groupNumRows);

            Console.WriteLine("Read Parquet file:");
            for (int i = 0; i < groupNumRows; ++i)
            {
                Console.WriteLine($"Timestamp: {groupTimestamps[i]}, ObjectId: {groupObjectIds[i]}, Value: {groupValues[i]}");
            }
        }

        file.Close();
    }
}
```

Run the program again:

```powershell
dotnet run
```

Output will look like this. Timestamps and number formatting depend on the execution time and current culture.

```text
Read Parquet file:
Timestamp: 2025-01-25 10:15:25 AM, ObjectId: 1, Value: 1.23
Timestamp: 2025-01-25 10:16:25 AM, ObjectId: 2, Value: 4.56
```

### 5. Inspect, Tune & Monitor Telemetry

Inspect the file's layout and encodings with `ParquetInspector`, generate and apply workload-specific writer/reader tuning recommendations with `ParquetTuningAdvisor`, and check session metrics via `GetMetricsSnapshot()`. See the [Diagnostics, Automated Tuning & Live Telemetry Guide](docs/diagnostics-and-tuning.md) for full details.

```csharp
using System;
using ParquetSharpRust;

// 1. Privacy-safe layout, encoding, and dictionary fallback inspection
ParquetFileInspectionReport inspection = ParquetInspector.Inspect("float_timeseries.parquet");
Console.WriteLine($"Rows: {inspection.NumRows}, Ratio: {inspection.OverallCompressionRatio:F2}x");

// 2. Deterministic tuning advisor (rules PSR_TUNE_001 .. PSR_TUNE_007)
ParquetTuningReport tuning = ParquetTuningAdvisor.Analyze(inspection, TuningGoal.Balanced);
var writerBuilder = new WriterPropertiesBuilder();
tuning.ApplyTo(writerBuilder);
Console.WriteLine(tuning.ToCSharpBuilderCode("writerBuilder"));

// 3. Per-reader / per-writer telemetry snapshots & live sizing
using var reader = new ParquetFileReader("float_timeseries.parquet");
_ = reader.RowGroup(0).Column(2).LogicalReader<float>().ReadAll((int)inspection.NumRows);
ReaderMetricsSnapshot metrics = reader.GetMetricsSnapshot();
Console.WriteLine($"Read {metrics.TotalRowsRead} rows across {metrics.FfiReadCalls} FFI calls.");
```

## Documentation

See the [API reference](docs/api), [Diagnostics, Automated Tuning & Live Telemetry Guide](docs/diagnostics-and-tuning.md), [Apache Parquet specification compatibility matrix](docs/parquet-spec-compatibility.md), and [major differences from ParquetSharp](#major-differences-from-parquetsharp). Type-specific pages cover [Arrow](docs/api/Arrow/README.md), [encryption](docs/api/Encryption), [I/O](docs/api/IO), [row-oriented APIs](docs/api/RowOriented), and [schemas](docs/api/Schema).

API tables compare against ParquetSharp **25.0.1**. ✓ marks APIs implemented end-to-end. ✗ marks absent or unimplemented APIs, including signature-only placeholders that throw `NotImplementedException` or `NotSupportedException` and managed-only no-ops. See [Major Differences from ParquetSharp](#major-differences-from-parquetsharp) for behavioral details.

## Performance

The [benchmark report](docs/benchmarks.md) compares six column-oriented and Apache Arrow write workloads against ParquetSharp (`25.0.1.2`, C++) and Parquet.Net (`6.1.0`, managed C#), including full methodology, warm managed GC allocations (`Allocated`), and peak live native heap usage (`NativePeak`).

### Benchmark Results (`100,000 rows`, `Snappy`, `.NET 11.0`)

Measured with the [Benchmarks workflow](.github/workflows/benchmarks.yml) configuration (`Job=InProcess`, `IterationTime=250ms`, `MinWarmupCount=3`, `MaxWarmupCount=6`, `MinIterationCount=10`, `MaxIterationCount=20`, `.NET 11.0.0`) on **Windows x64 (`win-x64`)** and **Linux x64 (`linux-x64`)** using `parquet 60.2.0`, `ParquetSharp 25.0.1.2`, `Parquet.Net 6.1.0`, and `Apache.Arrow 23.0.0`. Lower values are better.

| Workload (100k rows, Snappy) | ParquetSharpRust (Win / Linux) | ParquetSharp C++ (Win / Linux) | Parquet.Net (Win / Linux) | Rust GC `Allocated` | Rust `NativePeak` (vs C++) |
| :--- | ---: | ---: | ---: | ---: | ---: |
| **FloatTimeSeriesWrite** (`DateTime, int, float`) | **1.684 ms** / **0.842 ms** | 9.543 ms / 7.415 ms | 3.874 ms / 3.354 ms | **8.66 KB** | **1.98 MB** (vs 5.20 MB) |
| **DecimalWrite** (`DECIMAL(29, 3)`) | **8.949 ms** / **6.779 ms** | 20.021 ms / 13.809 ms | 31.652 ms / 32.348 ms | **7.44 KB** | **2.98 MB** (vs 9.00 MB) |
| **StringBinaryWrite** (`string?, byte[]?`) | **11.151 ms** / **9.160 ms** | 13.163 ms / 10.168 ms | 11.767 ms / 10.850 ms | **7.87 KB** | **2.84 MB** (vs 468 KB) |
| **NullablePrimitivesWrite** (5 nullable cols) | **8.418 ms** / 10.254 ms | 26.816 ms / 19.857 ms | 8.761 ms / **8.580 ms** | **11.51 KB** | **3.09 MB** (vs 7.83 MB) |
| **TemporalAndUuidWrite** (`DateOnly, TimeOnly, Guid, Half`) | **9.155 ms** / **6.649 ms** | 20.475 ms / 16.520 ms | 10.492 ms / 10.561 ms | **8.80 KB** | **3.67 MB** (vs 8.02 MB) |
| **ArrowRecordBatchWrite** (`Apache.Arrow.RecordBatch`) | **9.798 ms** / **8.942 ms** | 27.300 ms / 19.249 ms | 13.684 ms / 13.035 ms | **5.63 KB** | **5.40 MB** (vs 8.02 MB) |

### Key Takeaways

- **High write speed & minimal memory overhead:** In-memory column page staging (`StagingStorage::Memory` with a 256 MiB per-column and 1 GiB per-row-group disk spill threshold), single-call pinned primitive spans, zero-boxing `Nullable<T>` and temporal loops, `UInt128` decimal rescaling, single-pin UTF-8 interop arenas, and an Apache Arrow C Data Interface zero-copy bridge keep warm GC allocations around **~5.6–11.7 KB/op** (`0 B` during `ArrowRecordBatchWrite` batch writes) and native Rust peak memory at **1.98–5.40 MB** (compared to **5.2–9.0 MB** for C++ `ParquetSharp` and **2.7–7.8 MB** of managed GC allocations for `Parquet.Net`).
- **Trade-offs & workload nuances:** Across both Windows x64 and Linux x64, `ParquetSharpRust` leads all 6 Snappy 100k-row write workloads—including **5.4x–8.9x faster** `FloatTimeSeriesWrite`, **2.0x faster** `DecimalWrite`, **2.4x–3.1x faster** `NullablePrimitivesWrite`, **2.3x faster** `TemporalAndUuidWrite`, and **1.8x–3.0x faster** `ArrowRecordBatchWrite` than C++ `ParquetSharp`. For read workloads, `ParquetSharp` remains faster today on multi-MB bulk binary/string reads and page-index predicate pushdown.
- **Comparison notes:** Each benchmark uses the fastest dictionary setting for that workload (`ParquetSharpRust` defaults to dictionaries disabled for numeric/decimal/temporal/UUID and enabled for string/binary; `StringBinaryWrite` and `ArrowRecordBatchWrite` explicitly call `DisableDictionary()` for write throughput). Treat this as an application-level comparison; see [docs/benchmarks.md](docs/benchmarks.md) for 10,000-row and `Uncompressed` tables, dictionary tuning (`RustWriterTuning`), and methodology caveats.

Run the benchmark project from the repository root (or trigger the [Benchmarks workflow](.github/workflows/benchmarks.yml) in GitHub Actions):

```powershell
dotnet run --configuration Release --framework net11.0 --project csharp.benchmark\ParquetSharpRust.Benchmark.csproj -- --filter '*Write.*'
```

Always benchmark with your own schemas, row counts, and hardware—encoding choices, compression codecs, and dictionary cardinality all influence real-world throughput. Evaluate your workloads **both with and without dictionary encoding** (`WriterPropertiesBuilder.EnableDictionary()` vs. `DisableDictionary()`, globally or per column): disabling dictionaries on high-cardinality string/binary columns avoids hash-table overhead, whereas enabling dictionaries on low-cardinality columns reduces file size and native page memory.

## Planned Support

Support for additional platforms and architectures is planned for future releases, including ARM64, macOS, and Linux musl. Today's NuGet packaging includes **Windows x64 (`win-x64`)** and **glibc-based Linux x64 (`linux-x64`)** native libraries paired with **.NET 8, .NET 10, and .NET 11** managed assemblies. See the [Apache Parquet specification compatibility matrix](docs/parquet-spec-compatibility.md) and [API tables](docs/api) for per-type implementation status.

## Major Differences from ParquetSharp

### Backend and API coverage

- **Engine and schemas:** The backend is the Rust `parquet` crate, not Apache Parquet C++. Replace `using ParquetSharp;` with `using ParquetSharpRust;` only for supported APIs. Explicit schemas (`GroupNode` / `PrimitiveNode`) support required and optional groups, canonical three-level `LIST` and `MAP` containers, 12-byte `INTERVAL` leaves, `INT96` physical leaves, `GEOMETRY` and `GEOGRAPHY` `BYTE_ARRAY` leaves (`LogicalType.Geometry(...)` / `LogicalType.Geography(...)`), Parquet 2.14 `FILE` groups (`LogicalType.File()`), and unshredded or shredded `Variant` groups (`LogicalType.Variant()`).
- **Row-oriented and Arrow APIs:** `ParquetSharpRust.RowOriented` supports flat class/struct rows (`[MapToColumn]`, `[ParquetDecimalScale]`) and tuple arities 1–7. `ParquetSharpRust.Arrow` provides a managed `Apache.Arrow` bridge supporting scalar, temporal (including nanosecond `Timestamp` and `Time64` plus `INT96` coercion), decimal, `LargeString`/`LargeBinary`, `StringView`/`BinaryView`, `FixedSizeBinary`, `DictionaryArray`, extension metadata, and nested `List`/`LargeList`/`FixedSizeList`/`Struct`/`Map` schemas, alongside `SchemaManifest` hierarchy inspection and full `ArrowReaderProperties` / `ArrowWriterProperties` configuration.
- **Metadata and reader settings:** Metadata inspection covers `FileMetaData` (including `FileMetaData.Inspect(ParquetInspectionOptions?)`), `ParquetInspector.Inspect(...)` (`ParquetFileInspectionReport`, `RowGroupDistributionSummary`, `RowGroupSummary`, `ColumnInspectionSummary`, `ColumnStatisticsSummary`, `PageIndexInspectionSummary`), `ParquetTuningAdvisor.Analyze(...)` / `AnalyzeSample(...)` (`ParquetTuningReport`, `TuningRecommendation`, `TuningGoal`, `TuningSeverity`, `TuningImpact`, rules `PSR_TUNE_001`–`PSR_TUNE_007`), `RowGroupMetaData`, `ColumnCryptoMetaData`, `ColumnChunkMetaData` (including `DataPageOffset`, `DictionaryPageOffset`, `IndexPageOffset`, `ColumnIndexOffset`/`Length`, `OffsetIndexOffset`/`Length`, `BloomFilterOffset`/`Length`, `EncodingStats`, `KeyValueMetadata`, `SizeStatistics`, and `GeospatialStatistics`), `SchemaDescriptor`, `ColumnDescriptor`, typed `Statistics<TValue>` (`IsMinValueExact`, `IsMaxValueExact`, `HasNanCount`, `NanCount`), `ColumnIndex` / `ColumnIndex<TValue>`, `OffsetIndex`, and `RowGroupReader.GetBloomFilter(int)` (`BloomFilter`). On `ReaderProperties`, `BufferSize`, `MemoryPool`, `FileDecryptionProperties`, `FooterReadSize` (`SetFooterReadSize`), `ThriftContainerSizeLimit` (`SetThriftContainerSizeLimit`), `ThriftStringSizeLimit` (`SetThriftStringSizeLimit`), and `PageChecksumVerification` (`EnablePageChecksumVerification` / `DisablePageChecksumVerification`) are active; `EnableBufferedStream`/`DisableBufferedStream` toggle a managed flag without changing native reader behavior.
- **Memory pools, live telemetry, and placeholders:** `MemoryPool.SystemMemoryPool()` / `GetDefaultMemoryPool()` track managed rental buffers (`BytesAllocated`, `MaxMemory`), while `MemoryPool.NativeBytesAllocated`, `MemoryPool.NativeMaxMemory`, and `MemoryPool.ResetNativePeakMemory()` track live and peak allocations on the Rust native heap via a global tracking allocator; `JemallocMemoryPool()` and `MimallocMemoryPool()` throw `NotSupportedException`. Writers (`ParquetFileWriter`, `RowGroupWriter`, `Arrow.FileWriter`, `RowOriented.ParquetRowWriter<T>`) expose live active row-group sizing (`InProgressRows`, `EstimatedInProgressBytes`, `EstimatedMemoryBytes`) and `GetMetricsSnapshot()` (`WriterMetricsSnapshot`), readers (`ParquetFileReader`, `Arrow.FileReader`, `RowOriented.ParquetRowReader<T>`) expose `GetMetricsSnapshot()` (`ReaderMetricsSnapshot`), and `ParquetSharpRustTelemetry` (`Meter("ParquetSharpRust")`) publishes `System.Diagnostics.Metrics` counters and histograms. Unimplemented ParquetSharp members (`WriterPropertiesBuilder.MemoryPool`, `FileEncryptionProperties.FileAad`, `FileDecryptionPropertiesBuilder.AadPrefixVerifier`, `PlaintextFilesAllowed`, `AadPrefixVerifier.Verify`, and `CryptoFactory.RotateMasterKeys`) throw `NotImplementedException`.

### Writer defaults

Dictionaries default to enabled for string/binary (`BYTE_ARRAY` with `UTF8`, `JSON`, `ENUM`, `BSON`, or no logical annotation) and disabled for other types; explicit builder settings override this policy. Only `ParquetDataPageVersion.V2` is supported (`V1` throws `NotSupportedException`). Compression supports `Uncompressed`, `Snappy`, `Gzip`, `Brotli`, `Zstd`, and `Lz4` / `Lz4Frame` (`LZ4_RAW`); `Bz2`, `Lz4Hadoop`, and `Lzo` throw `NotSupportedException`. Fallback encodings support `Plain`, `Rle`, `RleDictionary`, `DeltaBinaryPacked`, `DeltaLengthByteArray`, `DeltaByteArray`, `ByteStreamSplit`, `Alp`, and `AlpRd` (`BitPacked` is rejected). Page indexes (`EnableWritePageIndex` / `DisableWritePageIndex`) are supported globally and per column on write; encrypted output requires a uniform page-index policy. Split-Block Bloom filters (`EnableBloomFilter` / `DisableBloomFilter`, `BloomFilterFpp`, `BloomFilterNdv`) are supported globally and per column. Statistics truncation (`SetMaxStatisticsSize`) and size-statistics level (`SetSizeStatisticsLevel`) default to `4096` bytes and `SizeStatisticsLevel.PageAndColumnChunk`. Page CRC32 checksums (`EnableWritePageChecksum` / `DisableWritePageChecksum` and `EnablePageChecksum` / `DisablePageChecksum`) are supported and disabled by default.

### Buffering and ownership

Readers use a native Rust `ReaderHandle` and 64-bit streaming `ChunkReader` (direct OS positional file reads for paths, on-demand chunk reads for seekable `Stream` and `RandomAccessFile`, and in-memory or temporary-file spill above 64 MiB for non-seekable streams) and materialize only the requested row groups and column chunks. Unencrypted writers stage encoded column chunks in memory up to 256 MiB per column and 1 GiB aggregate per row group before spilling to temporary files (while registering quantized `GC.AddMemoryPressure` in 64 MiB steps once staged native memory reaches 16 MiB); encrypted writers buffer the active row group in memory. `ParquetFileWriter.AppendBufferedRowGroup()` sets `RowGroupWriter.Buffered = true` and supports `RowGroupWriter.Column(int i)` in any column order and across interleaved batches; `AppendRowGroup()` writes columns sequentially via `NextColumn()`. `RowGroupWriter.TotalBytesWritten` and `TotalCompressedBytes` report live and finalized column byte metrics. Call `Close()` to observe write and flush failures. Managed schema and finalized writer-metadata snapshots survive writer disposal.

### Logical types and encryption

`Date`, `DateOnly`, and `DateTime` (plus nullable counterparts) are supported for `DATE` columns across logical column and row/tuple readers and writers (`Date` is the default `LogicalTypeFactory` mapping unless `DateAsDateOnly = true`). `string` and `byte[]` are supported for `UTF8`, `JSON`, `ENUM`, and `BSON` columns, and `LogicalTypeFactory`, `LogicalWriteConverterFactory`, and `LogicalReadConverterFactory` can be subclassed to customize type mappings (including `ByteArray` and `FixedLenByteArray` physical targets in `Column.CreateSchemaNode` and `LogicalColumnWriter<TElement>.WriteBatch`) and value conversion delegates. Nanosecond wrappers (`DateTimeNanos`, `TimeSpanNanos`) preserve exact values without implicit `DateTime`/`TimeSpan` truncation. Decimal precision is limited to 29 digits (`scale <= min(precision, 28)`); rescaling truncates toward zero, and opt-in `EnableStoreDecimalAsInteger()` stores precision `1..9` as `INT32` and `10..18` as `INT64`. `Float16` (`Half`) and optional `Null` (`LogicalType.Null()`) follow ParquetSharp's mappings, while `IntervalLogicalType` maps directly to 12-byte `byte[]` in default logical and row/tuple APIs. `Int96` (`PhysicalType.Int96`) is supported for physical column reads and writes and is coerced to `TimestampArray` by `Arrow.FileReader` according to `CoerceInt96TimestampUnit`. `LogicalType.Variant()` and `VariantLogicalType` match ParquetSharp's Variant logical type API, and `VariantValue` plus `RowGroupWriter.WriteVariant` / `RowGroupReader.ReadVariant` provide JSON conversion and automatic shredding/unshredding in addition to direct leaf-column access. `LogicalType.Geometry(string? crs = null)` (`GeometryLogicalType`) and `LogicalType.Geography(string? crs = null, EdgeInterpolationAlgorithm algorithm = EdgeInterpolationAlgorithm.Spherical)` (`GeographyLogicalType`) support Parquet 2.11.0 WKB `BYTE_ARRAY` columns with automatic `GeospatialStatistics` (`BoundingBox` and `GeospatialTypes`) on `ColumnChunkMetaData`, and `LogicalType.File()` (`FileLogicalType`) supports Parquet 2.14.0 external file reference groups. `ParquetCipher.AesGcmV1` supports 128-bit and 256-bit keys with explicit keys or KMS internal key material (`PKMT1`). External sidecars, master-key rotation, 192-bit keys, and `AesGcmCtrV1` are unsupported.

## Building

### Build prerequisites

Use the released .NET 11 SDK selected by [global.json](global.json), which allows newer stable patch releases within the configured feature band, along with the pinned Rust toolchain and cbindgen version. Install the .NET 8, .NET 10, and .NET 11 runtimes to run all tests and examples. Windows binding generation requires a Visual Studio C++ toolchain and Windows SDK. Managed code uses explicit usings.

### Windows

From the repository root:

```powershell
.\build_windows.ps1 verify
.\build_windows.ps1 build
.\build_windows.ps1 test
```

The build scripts generate or verify bindings and copy the native release library to managed outputs. Use `generate` to refresh the committed C header and P/Invoke declarations.

Native output is under `rust\target\x86_64-pc-windows-msvc\release`.

### Linux

Linux builds require a C compiler, Clang, and binutils in addition to the pinned tools. Ubuntu under WSL2 can build and run the Linux library. CI builds on Ubuntu 22.04.

```sh
bash ./build_unix.sh verify
bash ./build_unix.sh build
bash ./build_unix.sh test
```

From Windows PowerShell, run the Linux build in the current checkout through WSL:

```powershell
wsl --cd "$PWD" bash ./build_unix.sh test
```

Native output is under `rust/target/x86_64-unknown-linux-gnu/release`. macOS scripts remain development-only.

### Packaging

Both Windows x64 and Linux x64 native assets are required. First stage Linux from Ubuntu or WSL:

```sh
bash ./build_unix.sh stage
```

Then create and check the combined package from the same checkout on Windows:

```powershell
.\build_windows.ps1 pack
.\test_package.ps1
```

With the Windows asset already staged, Linux can also assemble and check the package. PowerShell 7 is required for these package scripts:

```sh
bash ./build_unix.sh pack
pwsh -NoProfile -File ./test_package.ps1
```

Packages are written under `artifacts\packages`. They include Windows x64 and Linux x64 native assets, .NET 8/10/11 assemblies, and third-party notices. Managed portable symbols are supplied in the companion `.snupkg`; native Windows PDBs remain in the native build/staging output and CI native artifacts because nuget.org's symbol server does not accept them. The package check reads the default package ID and version from the project; use `-PackagePath <nupkg>` to check a different package and its companion `.snupkg`. The [CI workflow](.github/workflows/build.yml) builds and tests native and managed assets on Linux x64 on pull requests, and builds both Windows x64 and Linux x64 assets, assembles the package, and verifies package consumers on manual runs. Publishing to nuget.org is a separate, manual opt-in after those checks pass.

The package bundles the native library and compression codecs; no separate native installation is needed on supported platforms. Consumer applications can use self-contained publishing to bundle .NET.

### Publishing and GitHub Releases

Run **Build and package** from the repository's **Actions** tab using **Run workflow**. Select `main` and enable `publish_release`. This option defaults to disabled. The `release` job runs only for a manual invocation on `main`, after the native, managed, packaging, and Windows/Linux package-consumption checks pass.

The workflow follows the Parquet.Net release pattern: publish the validated package and managed symbols to nuget.org first, then use `softprops/action-gh-release@v2` to create a GitHub Release for stable versions. Prerelease versions publish to NuGet only. Duplicate NuGet versions are skipped so a failed GitHub Release step can be retried.

The package version is read from its `.nuspec` and carried in `version.txt` alongside the validated package artifacts. The first heading in [release notes](docs/release-notes.md) must match that version. Its section is exported as `release-notes.md` and used as the GitHub Release body, following Parquet.Net's curated-note flow.

GitHub tags and release titles use the package version directly, starting with `0.1.0`; new tags target the exact commit tested by the workflow run. The release includes the `.nupkg` and companion `.snupkg`. Previously uploaded release assets are kept intact.

GitHub automatically supplies source ZIP and tar.gz downloads. The `.nupkg` contains the Windows x64 and Linux x64 native libraries; the `.snupkg` contains managed portable symbols. Native Windows PDBs remain in the native CI artifacts.

Configure the GitHub `release` environment with required reviewers to require approval before publishing. Set the `NUGET_USER` repository variable to your nuget.org profile name and configure NuGet Trusted Publishing for the `PackageTest.a74c9e2b` package, this repository, `build.yml`, and the `release` environment. Update any existing Trusted Publishing policy that still names the previous `nuget` environment.

The release job uses NuGet Trusted Publishing and the workflow's `GITHUB_TOKEN`, with `id-token: write` and `contents: write` limited to that job. No stored NuGet API key or personal access token is required. Published package versions are immutable: increment `VersionPrefix` in `csharp\ParquetSharpRust.csproj` and add a matching entry at the top of the release notes for each stable release.

## License

ParquetSharpRust is licensed under the [Apache License 2.0](LICENSE.txt). Third-party dependencies retain their own licenses; see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
