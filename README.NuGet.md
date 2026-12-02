# ParquetSharpRust

**The high-performance, memory-safe, and feature-complete Apache Parquet library for .NET.**

**ParquetSharpRust** pairs the official Apache Parquet Rust engine ([`parquet`](https://crates.io/crates/parquet) crate `60.2.0`) with the ergonomic C# API design pioneered by [ParquetSharp](https://github.com/G-Research/ParquetSharp)—delivering **near-100% Apache Parquet specification coverage**, **top-tier write throughput**, and **Rust's memory safety** in a self-contained NuGet package with zero C++ toolchain dependencies.

## Why ParquetSharpRust?

- **Near-100% Parquet Spec Coverage (`v2.14.0+`):** Supports all 8 physical types (including `INT96`), 19 logical types (including shredded & unshredded `VARIANT`, `GEOMETRY` & `GEOGRAPHY` with `GeospatialStatistics`, Parquet 2.14 `FILE` group annotations, `FLOAT16`/`Half`, `DECIMAL`, `UUID`, `INTERVAL`, nanosecond `TIMESTAMP`/`TIME`), modern encodings (`ALP`, `BYTE_STREAM_SPLIT`, `DELTA_*`, `RLE_DICTIONARY`), all modern compression codecs (`SNAPPY`, `ZSTD`, `GZIP`, `BROTLI`, `LZ4_RAW`), Page CRC32 checksums, Page Index writing & reader inspection (`ColumnIndex` / `OffsetIndex`), xxHash Split-Block Bloom filters (`BloomFilter`), `SizeStatistics` & exact/NaN statistics, and Parquet Modular Encryption (`AES_GCM_V1` with KMS support, including encrypted repeated `LIST`/`MAP` columns).
- **High Throughput & Minimal Memory Footprint:** Up to **3–13x faster** than `ParquetSharp` (C++) and up to **1.4–9.5x faster** than `Parquet.Net` across numeric, decimal, temporal, and Arrow workloads, while keeping warm managed GC allocations around **~5.9–11.8 KB/op** (`0 B` during `ArrowRecordBatchWrite` batch writes) and peak native heap usage **2–3x lower** than C++.
- **Rust Memory Safety & Predictable Lifetimes:** Built in safe Rust (`#![forbid(unsafe_op_in_unsafe_fn)]`, `#![deny(clippy::undocumented_unsafe_blocks)]`, Miri-verified FFI boundary) with a thin C ABI boundary, pure-Rust compression codecs (`zlib-rs`, `brotli`, `lz4_flex`), deterministic reference-counted `SafeHandle` (`WriterHandle` / `ReaderHandle`) lifetimes, petabyte-scale quantized `GC.AddMemoryPressure` tracking, and observable managed + native heap telemetry via `MemoryPool` (`NativeBytesAllocated`, `NativeMaxMemory`), live writer sizing (`InProgressRows`, `EstimatedInProgressBytes`, `EstimatedMemoryBytes`), `GetMetricsSnapshot()` (`WriterMetricsSnapshot` / `ReaderMetricsSnapshot`), and `System.Diagnostics.Metrics` (`Meter("ParquetSharpRust")`).
- **AI Agent Readiness & Closed-Loop Tuning:** Ships with `ParquetInspector` (`ParquetFileInspectionReport` and `FileMetaData.Inspect(...)`), `ParquetTuningAdvisor` (deterministic rule engine `PSR_TUNE_001`–`PSR_TUNE_007` across `TuningGoal` presets with `.ApplyTo(...)` and `.ToCSharpBuilderCode()`), and an embedded agent skill (`skills/parquetsharprust/SKILL.md`) plus `llms.txt` inside the NuGet package.
- **Four Ergonomic API Surfaces:**
  1. **Physical & Logical Column APIs:** Direct typed `ColumnReader` / `ColumnWriter` and extensible `LogicalTypeFactory` / converter pipelines.
  2. **Apache Arrow Bridge (`ParquetSharpRust.Arrow`):** Arrow C Data Interface (`FFI_ArrowArray` / `FFI_ArrowSchema`) zero-copy `RecordBatch` / `Table` reader and writer supporting nested `List`, `LargeList`, `FixedSizeList`, `Struct`, `Map`, `Dictionary`, `StringView`/`BinaryView`, and `INT96` coercion.
  3. **Semi-Structured `Variant` (`VariantValue`):** JSON interop and automatic scalar/object/array shredding and unshredding.
  4. **Row & Tuple Mapper (`ParquetSharpRust.RowOriented`):** Zero-boilerplate `[MapToColumn]` POCO/struct and tuple readers/writers.

---

## Parquet Specification Coverage

| Category | Supported in `ParquetSharpRust` |
| :--- | :--- |
| **Physical Types** | `BOOLEAN`, `INT32`, `INT64`, `INT96`, `FLOAT`, `DOUBLE`, `BYTE_ARRAY`, `FIXED_LEN_BYTE_ARRAY` (**8 / 8**) |
| **Logical Types** | `STRING` (`UTF8`), `MAP`, `LIST`, `ENUM`, `DECIMAL` (1–29 digits, binary & integer physical storage), `DATE` (`Date`, `DateOnly`, `DateTime`), `TIME` & `TIMESTAMP` (`MILLIS`, `MICROS`, `NANOS`), `INTERVAL`, `INTEGER` (`i8`–`i64`, `u8`–`u64`), `NULL`, `JSON`, `BSON`, `UUID` (`Guid`), `FLOAT16` (`Half`), `VARIANT` (v1 unshredded & shredded), `GEOMETRY` (`crs`), `GEOGRAPHY` (`crs`, `EdgeInterpolationAlgorithm`), `FILE` (Parquet 2.14 group annotation) |
| **Encodings** | `PLAIN`, `RLE_DICTIONARY` / `PLAIN_DICTIONARY`, `RLE`, `DELTA_BINARY_PACKED`, `DELTA_LENGTH_BYTE_ARRAY`, `DELTA_BYTE_ARRAY`, `BYTE_STREAM_SPLIT`, `ALP` & `ALP_RD` (Adaptive Lossless Floating-Point) |
| **Compression Codecs** | `UNCOMPRESSED`, `SNAPPY`, `ZSTD` (levels 1–22), `GZIP` (levels 0–9), `BROTLI` (levels 0–11), `LZ4_RAW` (`Lz4` / `Lz4Frame`) |
| **Integrity, Indexing & Security** | Data Page V2 (write/read) & V1 (read), Page CRC32 checksum writing & verification, global & per-column Page Index writing & reader inspection (`ColumnIndex<T>` / `OffsetIndex`), xxHash Split-Block Bloom filter writing & reader probing (`BloomFilter`), `Statistics<T>` (`IsMinValueExact`/`IsMaxValueExact`, `NanCount`), `SizeStatistics`, `GeospatialStatistics` (`BoundingBox` & `GeospatialTypes`), `SortingColumn`, Modular Encryption (`AES_GCM_V1` 128/256-bit, plaintext/encrypted footers, `IKmsClient` / `CryptoFactory`, encrypted `LIST`/`MAP`) |

See the full [Apache Parquet Specification Compatibility Matrix](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/parquet-spec-compatibility.md) for detailed spec tracking.

---

## Performance & Memory Snapshot

Measured in GitHub Actions CI (`100,000 rows`, `Snappy`, `.NET 11.0`, comparing `ParquetSharpRust 0.6.0` / `parquet 60.1.0` against `ParquetSharp 25.0.1.2` and `Parquet.Net 6.1.0`). Lower is better.

| Workload (100k rows, Snappy) | ParquetSharpRust (Win / Linux) | ParquetSharp C++ (Win / Linux) | Parquet.Net (Win / Linux) | Rust Managed `Allocated` | Rust `NativePeak` (vs C++) |
| :--- | ---: | ---: | ---: | ---: | ---: |
| **Float / Time-Series** | **0.94 ms** / **0.36 ms** | 7.03 ms / 4.89 ms | 2.61 ms / 3.45 ms | **9.5 KB** | **1.98 MB** (vs 5.2 MB) |
| **Decimal (`DECIMAL(29,3)`)** | **6.88 ms** / **4.58 ms** | 14.45 ms / 8.40 ms | 24.28 ms / 16.60 ms | **8.1 KB** | **2.98 MB** (vs 9.0 MB) |
| **Nullable String / Binary** | **8.05 ms** / 21.15 ms | 10.84 ms / **5.52 ms** | 8.55 ms / 6.04 ms | **8.6 KB** | **2.84 MB** (vs 0.4 MB) |
| **Nullable Primitives (5 cols)** | 7.83 ms / **3.76 ms** | 19.93 ms / 19.77 ms | **5.92 ms** / 9.87 ms | **12.7 KB** | **3.09 MB** (vs 7.8 MB) |
| **Temporal, UUID & Float16** | **6.78 ms** / **4.02 ms** | 15.80 ms / 15.06 ms | 7.83 ms / 10.20 ms | **9.6 KB** | **3.67 MB** (vs 8.0 MB) |
| **Apache Arrow `RecordBatch`** | **9.70 ms** / 22.34 ms | 25.39 ms / 10.67 ms | 9.94 ms / **8.71 ms** | **12.7 KB** | **3.12 MB** (vs 8.0 MB) |

Full methodology, uncompressed benchmarks, and tuning guidance are in the [Benchmark Report](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/benchmarks.md).

---

## Installation & Supported Platforms

```shell
dotnet add package PackageTest.a74c9e2b
```

- **Namespace & Assembly:** `ParquetSharpRust` (`using ParquetSharpRust;`)
- **Target Frameworks:** `.NET 8.0`, `.NET 10.0`, and `.NET 11.0`
- **Bundled Native Runtimes:** Windows x64 (`win-x64`) and glibc Linux x64 (`linux-x64`)—all native libraries and compression codecs are self-contained inside the package.

---

## Quickstart

### Write a Parquet File

In a console project that references the package, replace `Program.cs` with this example. It writes a Parquet file with `Timestamp`, `ObjectId`, and `Value` columns.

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

```shell
dotnet run
```

Expected output:

```text
Parquet file written successfully!
```

### Read a Parquet File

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

```shell
dotnet run
```

Output will look like this. Timestamps and number formatting depend on the execution time and current culture.

```text
Read Parquet file:
Timestamp: 2025-01-25 10:15:25 AM, ObjectId: 1, Value: 1.23
Timestamp: 2025-01-25 10:16:25 AM, ObjectId: 2, Value: 4.56
```

### Inspect, Tune & Monitor Telemetry

```csharp
using System;
using ParquetSharpRust;

// 1. Inspect layout, encodings, and dictionary fallback (privacy-safe defaults)
ParquetFileInspectionReport inspection = ParquetInspector.Inspect("float_timeseries.parquet");

// 2. Generate and apply workload tuning recommendations (PSR_TUNE_001 .. PSR_TUNE_007)
ParquetTuningReport tuning = ParquetTuningAdvisor.Analyze(inspection, TuningGoal.Balanced);
var writerBuilder = new WriterPropertiesBuilder();
tuning.ApplyTo(writerBuilder);
Console.WriteLine(tuning.ToCSharpBuilderCode("writerBuilder"));

// 3. Query per-writer / per-reader runtime metrics snapshots
using var reader = new ParquetFileReader("float_timeseries.parquet");
_ = reader.RowGroup(0).Column(2).LogicalReader<float>().ReadAll((int)inspection.NumRows);
ReaderMetricsSnapshot metrics = reader.GetMetricsSnapshot();
Console.WriteLine($"Read {metrics.TotalRowsRead} rows ({metrics.FfiReadCalls} FFI calls).");
```

---

## Documentation & Resources

- **[Project README & Architecture Guide](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md)**
- **[Diagnostics, Automated Tuning & Live Telemetry Guide](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/diagnostics-and-tuning.md)**
- **[Apache Parquet Spec Compatibility Matrix](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/parquet-spec-compatibility.md)**
- **[API Reference](https://github.com/gopikrishnareddy93/ParquetSharpRust/tree/main/docs/api)** ([Arrow](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/api/Arrow/README.md) · [Encryption](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/api/Encryption/README.md) · [Row-Oriented](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/api/RowOriented/README.md) · [I/O](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/api/IO/README.md) · [Schema](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/api/Schema/README.md))
- **[Benchmarks & Memory Diagnostics](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/benchmarks.md)**
- **[Migration Notes from ParquetSharp](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/README.md#major-differences-from-parquetsharp)**

## License

Licensed under the [Apache License 2.0](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/LICENSE.txt). Third-party notices are bundled in the package and [THIRD-PARTY-NOTICES.txt](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/THIRD-PARTY-NOTICES.txt).

