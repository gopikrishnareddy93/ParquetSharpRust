# ParquetSharpRust

**The high-performance, memory-safe, and feature-complete Apache Parquet library for .NET.**

**ParquetSharpRust** pairs the official Apache Parquet Rust engine ([`parquet`](https://crates.io/crates/parquet) crate `60.2.0`) with the ergonomic C# API design pioneered by [ParquetSharp](https://github.com/G-Research/ParquetSharp)—delivering **near-100% Apache Parquet specification coverage**, **top-tier write throughput**, and **Rust's memory safety** in a self-contained NuGet package with zero C++ toolchain dependencies.

## Why ParquetSharpRust?

- **Near-100% Parquet Spec Coverage (`v2.14.0+`):** Supports all 8 physical types (including `INT96`), 19 logical types (including shredded & unshredded `VARIANT`, `GEOMETRY` & `GEOGRAPHY` with `GeospatialStatistics`, Parquet 2.14 `FILE` group annotations, `FLOAT16`/`Half`, `DECIMAL`, `UUID`, `INTERVAL`, nanosecond `TIMESTAMP`/`TIME`), modern encodings (`ALP`, `BYTE_STREAM_SPLIT`, `DELTA_*`, `RLE_DICTIONARY`), all modern compression codecs (`SNAPPY`, `ZSTD`, `GZIP`, `BROTLI`, `LZ4_RAW`), Page CRC32 checksums, Page Index writing & reader inspection (`ColumnIndex` / `OffsetIndex`), xxHash Split-Block Bloom filters (`BloomFilter`), `SizeStatistics` & exact/NaN statistics, and Parquet Modular Encryption (`AES_GCM_V1` with KMS support, including encrypted repeated `LIST`/`MAP` columns).
- **High Throughput & Minimal Memory Footprint:** Up to **2–9x faster** than `ParquetSharp` (C++) and up to **1.2–4.8x faster** than `Parquet.Net` across numeric, decimal, temporal, string/binary, and Arrow workloads, while keeping warm managed GC allocations around **~5.6–11.7 KB/op** (`0 B` during `ArrowRecordBatchWrite` batch writes) and peak native heap usage **1.5–3x lower** than C++.
- **Rust Memory Safety & Predictable Lifetimes:** Built in safe Rust (`#![forbid(unsafe_op_in_unsafe_fn)]`, `#![deny(clippy::undocumented_unsafe_blocks)]`, Miri-verified FFI boundary) with a thin C ABI boundary, pure-Rust compression codecs (`zlib-rs`, `brotli`, `lz4_flex`), deterministic reference-counted `SafeHandle` (`WriterHandle` / `ReaderHandle`) lifetimes, petabyte-scale quantized `GC.AddMemoryPressure` tracking, and observable managed + native heap telemetry via `MemoryPool` (`NativeBytesAllocated`, `NativeMaxMemory`), live writer sizing (`InProgressRows`, `EstimatedInProgressBytes`, `EstimatedMemoryBytes`), `GetMetricsSnapshot()` (`WriterMetricsSnapshot` / `ReaderMetricsSnapshot`), and `System.Diagnostics.Metrics` (`Meter("ParquetSharpRust")`).
- **AI Agent Readiness, Native AOT & Closed-Loop Tuning:** Ships with `IsAotCompatible` and `IsTrimmable` enabled across `net8.0`, `net10.0`, and `net11.0` (`[LibraryImport]` + `[SuppressGCTransition]`, `System.Text.Json` source generation via `ParquetJsonSerializerContext`, and Windows CET/CFG + Linux full RELRO binary hardening), alongside `ParquetInspector` (`ParquetFileInspectionReport` and `FileMetaData.Inspect(...)`), `ParquetTuningAdvisor` (deterministic rule engine `PSR_TUNE_001`–`PSR_TUNE_007` across `TuningGoal` presets with `.ApplyTo(...)` and `.ToCSharpBuilderCode()`), and an embedded agent skill (`skills/parquetsharprust/SKILL.md`) plus `llms.txt` inside the NuGet package.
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

Measured with BenchmarkDotNet (`100,000 rows`, `Snappy`, `.NET 11.0`, comparing `ParquetSharpRust` / `parquet 60.2.0` against `ParquetSharp 25.0.1.2` and `Parquet.Net 6.1.0`). Lower is better.

| Workload (100k rows, Snappy) | ParquetSharpRust (Win / Linux) | ParquetSharp C++ (Win / Linux) | Parquet.Net (Win / Linux) | Rust Managed `Allocated` | Rust `NativePeak` (vs C++) |
| :--- | ---: | ---: | ---: | ---: | ---: |
| **Float / Time-Series** | **1.68 ms** / **0.84 ms** | 9.54 ms / 7.41 ms | 3.87 ms / 3.35 ms | **8.7 KB** | **1.98 MB** (vs 5.2 MB) |
| **Decimal (`DECIMAL(29,3)`)** | **8.95 ms** / **6.78 ms** | 20.02 ms / 13.81 ms | 31.65 ms / 32.35 ms | **7.4 KB** | **2.98 MB** (vs 9.0 MB) |
| **Nullable String / Binary** | **11.15 ms** / **9.16 ms** | 13.16 ms / 10.17 ms | 11.77 ms / 10.85 ms | **7.9 KB** | **2.84 MB** (vs 0.5 MB) |
| **Nullable Primitives (5 cols)** | **8.42 ms** / 10.25 ms | 26.82 ms / 19.86 ms | 8.76 ms / **8.58 ms** | **11.5 KB** | **3.09 MB** (vs 7.8 MB) |
| **Temporal, UUID & Float16** | **9.16 ms** / **6.65 ms** | 20.48 ms / 16.52 ms | 10.49 ms / 10.56 ms | **8.8 KB** | **3.67 MB** (vs 8.0 MB) |
| **Apache Arrow `RecordBatch`** | **9.80 ms** / **8.94 ms** | 27.30 ms / 19.25 ms | 13.68 ms / 13.04 ms | **5.6 KB** | **5.40 MB** (vs 8.0 MB) |

Full methodology, uncompressed benchmarks, and tuning guidance are in the [Benchmark Report](https://github.com/gopikrishnareddy93/ParquetSharpRust/blob/main/docs/benchmarks.md).

---

## Installation & Supported Platforms

```shell
dotnet add package ParquetSharpRust
```

- **Package ID, Namespace & Assembly:** `ParquetSharpRust` (`using ParquetSharpRust;`)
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

