# ParquetSharpRust

**ParquetSharpRust** is a high-performance, memory-safe Apache Parquet library for .NET powered by the official Apache Parquet Rust engine ([`parquet`](https://crates.io/crates/parquet) crate `60.3.0`) behind an ergonomic C# API compatible with [ParquetSharp](https://github.com/G-Research/ParquetSharp)—delivering **near-100% Apache Parquet specification coverage (`v2.14.0+`)** in a self-contained NuGet package with zero C++ toolchain dependencies.

```shell
dotnet add package ParquetSharpRust
```

## Platform Support

- **Target Frameworks:** `.NET 8.0`, `.NET 10.0`, and `.NET 11.0` (`IsAotCompatible` and `IsTrimmable`)
- **Bundled Native Runtimes:** Windows (`win-x64`, `win-arm64`), glibc Linux (`linux-x64`, `linux-arm64`), musl Linux (`linux-musl-x64`, `linux-musl-arm64`), and macOS Arm64 only (`osx-arm64`).
- **Package Layout:** One `.nupkg` includes managed assemblies under `lib/<tfm>/` and native libraries with bundled codecs under `runtimes/<rid>/native/`. For RID-specific publish, choose the target architecture and, on Linux, libc.
- **Debug Symbols:** The `.snupkg` contains managed portable PDBs. Use the same version's `ParquetSharpRust-native-symbols-<version>.zip` from [GitHub Releases](https://github.com/gopikrishnareddy93/ParquetSharpRust/releases) for Windows PDBs, Linux `.debug` files, and macOS `.dSYM` bundles.

## Key Features

- **Cooperative Cancellation:** `CancellationToken` overloads for selected reader, writer, and inspection operations retain the existing signatures. Cancellation throws `OperationCanceledException` at checkpoints; it does not add asynchronous I/O. See the [API cancellation matrix](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/api/README.md#cooperative-cancellation).
- **Near-100% Parquet Specification Coverage (`v2.14.0+`):** Full physical/logical type, encoding, codec, indexing, and modular encryption coverage backed by the official Rust `parquet` engine (see the [Apache Parquet Specification Compatibility Matrix](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/parquet-spec-compatibility.md)).
- **Four API Surfaces:**
  1. **Physical & Logical Columns:** Typed `ColumnReader` / `ColumnWriter` and extensible `LogicalTypeFactory` / converter pipelines.
  2. **Apache Arrow Bridge (`ParquetSharpRust.Arrow`):** Zero-copy Arrow C Data Interface `RecordBatch` / `Table` reader and writer supporting nested `List`, `LargeList`, `FixedSizeList`, `Struct`, `Map`, `Dictionary`, `StringView`/`BinaryView`, and `INT96` coercion.
  3. **Semi-Structured `Variant` (`VariantValue`):** JSON interop and automatic scalar/object/array shredding and unshredding.
  4. **Row & Tuple Mapper (`ParquetSharpRust.RowOriented`):** `[MapToColumn]` POCO/struct and tuple readers/writers.
- **Diagnostics, Automated Tuning & Telemetry:** Built-in `ParquetInspector` (`ParquetFileInspectionReport`), deterministic `ParquetTuningAdvisor` (rules `PSR_TUNE_001`–`PSR_TUNE_007`), live writer/reader telemetry (`GetMetricsSnapshot()`, `MemoryPool`, and `System.Diagnostics.Metrics` `Meter("ParquetSharpRust")`), and an embedded AI agent skill (`skills/parquetsharprust/SKILL.md`) plus `llms.txt`.

## Parquet Specification Coverage

| Category | Supported in `ParquetSharpRust` |
| :--- | :--- |
| **Physical Types** | `BOOLEAN`, `INT32`, `INT64`, `INT96`, `FLOAT`, `DOUBLE`, `BYTE_ARRAY`, `FIXED_LEN_BYTE_ARRAY` (**8 / 8**) |
| **Logical Types** | `STRING` (`UTF8`), `MAP`, `LIST`, `ENUM`, `DECIMAL` (1–29 digits, binary & integer storage), `DATE` (`Date`, `DateOnly`, `DateTime`), `TIME` & `TIMESTAMP` (`MILLIS`, `MICROS`, `NANOS`), `INTERVAL`, `INTEGER` (`i8`–`i64`, `u8`–`u64`), `NULL`, `JSON`, `BSON`, `UUID` (`Guid`), `FLOAT16` (`Half`), `VARIANT` (v1 unshredded & shredded), `GEOMETRY` (`crs`), `GEOGRAPHY` (`crs`, `EdgeInterpolationAlgorithm`), `FILE` (Parquet 2.14 group annotation) |
| **Encodings** | `PLAIN`, `RLE_DICTIONARY` / `PLAIN_DICTIONARY`, `RLE`, `DELTA_BINARY_PACKED`, `DELTA_LENGTH_BYTE_ARRAY`, `DELTA_BYTE_ARRAY`, `BYTE_STREAM_SPLIT`, `ALP` & `ALP_RD` |
| **Compression Codecs** | `UNCOMPRESSED`, `SNAPPY`, `ZSTD` (levels 1–22), `GZIP` (levels 0–9), `BROTLI` (levels 0–11), `LZ4_RAW` (`Lz4` / `Lz4Frame`) |
| **Integrity, Indexing & Security** | Data Page V2 (write/read) & V1 (read), Page CRC32 checksums, Page Index (`ColumnIndex<T>` / `OffsetIndex`), xxHash Split-Block Bloom filters (`BloomFilter`), `Statistics<T>`, `SizeStatistics`, `GeospatialStatistics` (`BoundingBox`), `SortingColumn`, Modular Encryption (`AES_GCM_V1` 128/256-bit, `IKmsClient` / `CryptoFactory`, encrypted `LIST`/`MAP`) |

## Performance & Memory Snapshot

Measured with BenchmarkDotNet (`100,000 rows`, `Snappy`, `.NET 11.0`, comparing `ParquetSharpRust` / `parquet 60.3.0` against `ParquetSharp 26.0.0` and `Parquet.Net 6.1.0`). Lower is better.

| Workload (100k rows, Snappy) | ParquetSharpRust (Win / Linux) | ParquetSharp C++ (Win / Linux) | Parquet.Net (Win / Linux) | Rust Managed `Allocated` | Rust `NativePeak` (vs C++) |
| :--- | ---: | ---: | ---: | ---: | ---: |
| **Float / Time-Series** | **1.84 ms** / **0.93 ms** | 9.98 ms / 11.07 ms | 4.29 ms / 6.21 ms | **72.7 KB** | **1.98 MB** (vs 5.2 MB) |
| **Decimal (`DECIMAL(29,3)`)** | **8.61 ms** / **9.78 ms** | 19.21 ms / 17.71 ms | 31.97 ms / 33.27 ms | **1,031.5 KB** | **6.09 MB** (vs 9.0 MB) |
| **Nullable String / Binary** | **11.37 ms** / **9.58 ms** | 14.58 ms / 12.54 ms | 12.32 ms / 13.88 ms | **136.0 KB** | **2.84 MB** (vs 411.0 KB) |
| **Nullable Primitives (5 cols)** | **8.73 ms** / **8.20 ms** | 26.54 ms / 27.14 ms | 10.02 ms / 12.03 ms | **331.1 KB** | **3.09 MB** (vs 7.8 MB) |
| **Temporal, UUID & Float16** | **9.03 ms** / **6.79 ms** | 21.39 ms / 21.47 ms | 11.21 ms / 14.98 ms | **200.9 KB** | **3.67 MB** (vs 8.0 MB) |
| **Apache Arrow `RecordBatch`** | **9.77 ms** / **11.00 ms** | 27.69 ms / 23.45 ms | 13.48 ms / 16.33 ms | **5.6 KB** | **5.40 MB** (vs 8.0 MB) |

Full methodology, uncompressed benchmarks, and tuning guidance are in the [Benchmark Report](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/benchmarks.md).

## Quickstart

### Write a Parquet File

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

### Read a Parquet File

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

### Inspect, Tune & Monitor Telemetry

```csharp
using System;
using ParquetSharpRust;

ParquetFileInspectionReport inspection = ParquetInspector.Inspect("float_timeseries.parquet");

ParquetTuningReport tuning = ParquetTuningAdvisor.Analyze(inspection, TuningGoal.Balanced);
var writerBuilder = new WriterPropertiesBuilder();
tuning.ApplyTo(writerBuilder);
Console.WriteLine(tuning.ToCSharpBuilderCode("writerBuilder"));

using var reader = new ParquetFileReader("float_timeseries.parquet");
_ = reader.RowGroup(0).Column(2).LogicalReader<float>().ReadAll((int)inspection.NumRows);
ReaderMetricsSnapshot metrics = reader.GetMetricsSnapshot();
Console.WriteLine($"Read {metrics.TotalRowsRead} rows ({metrics.FfiReadCalls} FFI calls).");
```

## Documentation & Resources

- **[Project README](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md)**
- **[Diagnostics, Automated Tuning & Live Telemetry Guide](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/diagnostics-and-tuning.md)**
- **[Apache Parquet Spec Compatibility Matrix](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/parquet-spec-compatibility.md)**
- **[API Reference](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/main/docs/api)** ([Arrow](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/api/Arrow/README.md) · [Encryption](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/api/Encryption/README.md) · [Row-Oriented](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/api/RowOriented/README.md) · [I/O](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/api/IO/README.md) · [Schema](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/api/Schema/README.md))
- **[Benchmarks & Memory Diagnostics](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/benchmarks.md)**
- **[Release Notes](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/release-notes.md)**

## License

Licensed under the [Apache License 2.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/LICENSE.txt). Third-party notices are bundled in the package and [THIRD-PARTY-NOTICES.txt](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/THIRD-PARTY-NOTICES.txt).

