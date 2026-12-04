# ParquetSharpRust

<img src="docs/images/logo.png" alt="ParquetSharpRust logo" width="128" height="128" align="right" />

[![Build and package](https://github.com/gopikrishnareddy93/ParquetSharpRust/actions/workflows/build.yml/badge.svg)](https://github.com/gopikrishnareddy93/ParquetSharpRust/actions/workflows/build.yml)

**ParquetSharpRust** is a high-performance, memory-safe Apache Parquet library for .NET powered by the official Apache Parquet Rust engine ([`parquet`](https://crates.io/crates/parquet) crate `60.2.0`) behind an ergonomic C# API compatible with [ParquetSharp](https://github.com/G-Research/ParquetSharp), delivering **near-100% Apache Parquet specification coverage (`v2.14.0+`)** in a self-contained NuGet package with zero C++ toolchain dependencies.

### Platform Support

Supported platforms in the current NuGet package (`win-x64` and glibc `linux-x64`):

| Chip | Linux | Windows | macOS |
|:---|:---:|:---:|:---:|
| x64 | ✓ | ✓ | ✗ |
| arm64 | ✗ | ✗ | ✗ |

Managed assets target **.NET 8, .NET 10, and .NET 11** (`IsAotCompatible` and `IsTrimmable`). Support for additional platforms and architectures—including ARM64, macOS, and Linux musl—is planned for future releases.

## Key Features

- **Near-100% Parquet Specification Coverage (`v2.14.0+`):** All 8 physical types (including `INT96`), 19 logical types (`STRING`, `MAP`, `LIST`, `ENUM`, `DECIMAL`, `DATE`, `TIME`, `TIMESTAMP`, `INTERVAL`, signed/unsigned `INTEGER`, `NULL`, `JSON`, `BSON`, `UUID`, `FLOAT16`/`Half`, unshredded & shredded `VARIANT`, `GEOMETRY` & `GEOGRAPHY`, and `FILE`), all modern encodings (`PLAIN`, `RLE_DICTIONARY`, `RLE`, `DELTA_*`, `BYTE_STREAM_SPLIT`, `ALP` / `ALP_RD`), and bundled `Uncompressed`, `Snappy`, `Gzip`, `Brotli`, `Zstd`, and `LZ4_RAW` codecs. See the [Apache Parquet specification compatibility matrix](docs/parquet-spec-compatibility.md).
- **Four API Surfaces:**
  1. **Physical & Logical Columns:** Typed `ColumnReader` / `ColumnWriter` and extensible `LogicalTypeFactory` / converter pipelines.
  2. **Apache Arrow Bridge (`ParquetSharpRust.Arrow`):** Zero-copy Arrow C Data Interface `RecordBatch` / `Table` reader and writer (including nested `List`, `LargeList`, `FixedSizeList`, `Struct`, `Map`, `Dictionary`, `StringView`/`BinaryView`, and `INT96` coercion).
  3. **Semi-Structured `Variant` (`VariantValue`):** JSON conversion and automatic scalar/object/array shredding and unshredding.
  4. **Row & Tuple Mapper (`ParquetSharpRust.RowOriented`):** `[MapToColumn]` POCO/struct and tuple readers/writers.
- **Indexing, Integrity & Modular Encryption:** Typed `Statistics<TValue>`, `SizeStatistics`, `GeospatialStatistics` (`BoundingBox`), global and per-column Page Index writing and reader inspection (`ColumnIndex` / `OffsetIndex`), xxHash Split-Block Bloom filters (`BloomFilter`), Page CRC32 checksums, and `AES_GCM_V1` modular encryption (explicit keys or `IKmsClient`).
- **Diagnostics, Automated Tuning & Telemetry:** `ParquetInspector` (`ParquetFileInspectionReport`), deterministic `ParquetTuningAdvisor` (rules `PSR_TUNE_001`–`PSR_TUNE_007`), live writer/reader telemetry (`GetMetricsSnapshot()`, `MemoryPool`, and `System.Diagnostics.Metrics` `Meter("ParquetSharpRust")`), plus an embedded agent skill (`skills/parquetsharprust/SKILL.md`) and `llms.txt` inside the NuGet package.

## Quickstart

### 1. Install the Package

```shell
dotnet new console -n ParquetExample
cd ParquetExample
dotnet add package ParquetSharpRust
```

### 2. Write a Parquet File

```csharp
using System;
using ParquetSharpRust;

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
```

### 3. Read a Parquet File

```csharp
using System;
using ParquetSharpRust;

using var file = new ParquetFileReader("float_timeseries.parquet");

for (int rowGroup = 0; rowGroup < file.FileMetaData.NumRowGroups; ++rowGroup)
{
    using var rowGroupReader = file.RowGroup(rowGroup);
    int numRows = checked((int)rowGroupReader.MetaData.NumRows);

    var timestamps = rowGroupReader.Column(0).LogicalReader<DateTime>().ReadAll(numRows);
    var objectIds = rowGroupReader.Column(1).LogicalReader<int>().ReadAll(numRows);
    var values = rowGroupReader.Column(2).LogicalReader<float>().ReadAll(numRows);

    for (int i = 0; i < numRows; ++i)
    {
        Console.WriteLine($"Timestamp: {timestamps[i]}, ObjectId: {objectIds[i]}, Value: {values[i]}");
    }
}

file.Close();
```

### 4. Inspect, Tune & Monitor Telemetry

```csharp
using System;
using ParquetSharpRust;

ParquetFileInspectionReport inspection = ParquetInspector.Inspect("float_timeseries.parquet");
Console.WriteLine($"Rows: {inspection.NumRows}, Ratio: {inspection.OverallCompressionRatio:F2}x");

ParquetTuningReport tuning = ParquetTuningAdvisor.Analyze(inspection, TuningGoal.Balanced);
var writerBuilder = new WriterPropertiesBuilder();
tuning.ApplyTo(writerBuilder);
Console.WriteLine(tuning.ToCSharpBuilderCode("writerBuilder"));

using var reader = new ParquetFileReader("float_timeseries.parquet");
_ = reader.RowGroup(0).Column(2).LogicalReader<float>().ReadAll((int)inspection.NumRows);
ReaderMetricsSnapshot metrics = reader.GetMetricsSnapshot();
Console.WriteLine($"Read {metrics.TotalRowsRead} rows across {metrics.FfiReadCalls} FFI calls.");
```

## Documentation

- [API Reference](docs/api) ([Arrow](docs/api/Arrow/README.md) · [Encryption](docs/api/Encryption/README.md) · [I/O](docs/api/IO/README.md) · [Row-Oriented](docs/api/RowOriented/README.md) · [Schema](docs/api/Schema/README.md))
- [Diagnostics, Automated Tuning & Live Telemetry Guide](docs/diagnostics-and-tuning.md)
- [Apache Parquet Specification Compatibility Matrix](docs/parquet-spec-compatibility.md)
- [Benchmarks & Memory Diagnostics](docs/benchmarks.md)
- [Release Notes](docs/release-notes.md)

## Performance

Measured with the [Benchmarks workflow](.github/workflows/benchmarks.yml) configuration (`Job=InProcess`, `IterationTime=250ms`, `MinWarmupCount=3`, `MaxWarmupCount=6`, `MinIterationCount=10`, `MaxIterationCount=20`, `.NET 11.0.0`) on **Windows x64 (`win-x64`)** and **Linux x64 (`linux-x64`)** using `parquet 60.2.0`, `ParquetSharp 25.0.1.2`, `Parquet.Net 6.1.0`, and `Apache.Arrow 23.0.0`. Lower values are better.

| Workload (100k rows, Snappy) | ParquetSharpRust (Win / Linux) | ParquetSharp C++ (Win / Linux) | Parquet.Net (Win / Linux) | Rust GC `Allocated` | Rust `NativePeak` (vs C++) |
| :--- | ---: | ---: | ---: | ---: | ---: |
| **FloatTimeSeriesWrite** (`DateTime, int, float`) | **1.684 ms** / **0.842 ms** | 9.543 ms / 7.415 ms | 3.874 ms / 3.354 ms | **8.66 KB** | **1.98 MB** (vs 5.20 MB) |
| **DecimalWrite** (`DECIMAL(29, 3)`) | **8.949 ms** / **6.779 ms** | 20.021 ms / 13.809 ms | 31.652 ms / 32.348 ms | **7.44 KB** | **2.98 MB** (vs 9.00 MB) |
| **StringBinaryWrite** (`string?, byte[]?`) | **11.151 ms** / **9.160 ms** | 13.163 ms / 10.168 ms | 11.767 ms / 10.850 ms | **7.87 KB** | **2.84 MB** (vs 468 KB) |
| **NullablePrimitivesWrite** (5 nullable cols) | **8.418 ms** / 10.254 ms | 26.816 ms / 19.857 ms | 8.761 ms / **8.580 ms** | **11.51 KB** | **3.09 MB** (vs 7.83 MB) |
| **TemporalAndUuidWrite** (`DateOnly, TimeOnly, Guid, Half`) | **9.155 ms** / **6.649 ms** | 20.475 ms / 16.520 ms | 10.492 ms / 10.561 ms | **8.80 KB** | **3.67 MB** (vs 8.02 MB) |
| **ArrowRecordBatchWrite** (`Apache.Arrow.RecordBatch`) | **9.798 ms** / **8.942 ms** | 27.300 ms / 19.249 ms | 13.684 ms / 13.035 ms | **5.63 KB** | **5.40 MB** (vs 8.02 MB) |

See [docs/benchmarks.md](docs/benchmarks.md) for full methodology, 10,000-row and `Uncompressed` tables, and dictionary encoding tuning (`RustWriterTuning`). To run the benchmarks locally:

```powershell
dotnet run --configuration Release --framework net11.0 --project csharp.benchmark\ParquetSharpRust.Benchmark.csproj -- --filter '*Write.*'
```

## Major Differences from ParquetSharp

- **Writer defaults:** Dictionary encoding defaults to enabled for string/binary (`BYTE_ARRAY` with `UTF8`, `JSON`, `ENUM`, `BSON`, or no logical annotation) and disabled for other types; explicit `WriterPropertiesBuilder` settings override this default. Only `ParquetDataPageVersion.V2` is supported on write (`V1` throws `NotSupportedException`). Supported codecs are `Uncompressed`, `Snappy`, `Gzip`, `Brotli`, `Zstd`, and `Lz4` / `Lz4Frame` (`LZ4_RAW`); `Bz2`, `Lz4Hadoop`, and `Lzo` throw `NotSupportedException`.
- **Buffering and streaming:** Readers use a 64-bit streaming native `ChunkReader` and materialize only requested row groups and column chunks. Unencrypted writers stage encoded column chunks in memory up to `256 MiB` per column and `1 GiB` per row group before spilling to temporary files; encrypted writers buffer the active row group in memory. Call `Close()` to observe write and flush failures.
- **Logical types & encryption:** `Date` is the default `DATE` mapping unless `LogicalTypeFactory.DateAsDateOnly = true` (`Date`, `DateOnly`, and `DateTime` are all supported). Decimal precision is supported up to 29 digits (`scale <= min(precision, 28)`). `ParquetCipher.AesGcmV1` supports 128-bit and 256-bit keys with explicit keys or KMS internal key material (`PKMT1`); external sidecars, master-key rotation, 192-bit keys, and `AesGcmCtrV1` are not supported.
- **Unimplemented placeholders:** `JemallocMemoryPool()` and `MimallocMemoryPool()` throw `NotSupportedException`. `WriterPropertiesBuilder.MemoryPool`, `FileEncryptionProperties.FileAad`, `FileDecryptionPropertiesBuilder.AadPrefixVerifier`, `PlaintextFilesAllowed`, `AadPrefixVerifier.Verify`, and `CryptoFactory.RotateMasterKeys` throw `NotImplementedException`. `ReaderProperties.EnableBufferedStream` / `DisableBufferedStream` toggle a managed flag without changing native reader behavior.

## Building & Packaging

See [CONTRIBUTING.md](CONTRIBUTING.md) for full toolchain prerequisites and development workflows.

- **Windows (`win-x64`):**
  ```powershell
  .\build_windows.ps1 verify
  .\build_windows.ps1 build
  .\build_windows.ps1 test
  ```
- **Linux (`linux-x64` or WSL2):**
  ```sh
  bash ./build_unix.sh verify
  bash ./build_unix.sh build
  bash ./build_unix.sh test
  ```
- **NuGet Package Assembly & Verification:**
  ```sh
  bash ./build_unix.sh stage
  ```
  ```powershell
  .\build_windows.ps1 pack
  .\test_package.ps1
  ```
- **Releases:** Run the **Build and package** workflow on `main` with `publish_release` enabled. The workflow validates that the top version heading in [docs/release-notes.md](docs/release-notes.md) (`## [x.y.z](...) - (YYYY-MM-DD)`) matches `VersionPrefix` in `csharp\ParquetSharpRust.csproj`, publishes `.nupkg` / `.snupkg` via NuGet Trusted Publishing, and creates a GitHub Release.

## License

ParquetSharpRust is licensed under the [Apache License 2.0](LICENSE.txt). Third-party dependencies retain their own licenses; see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
