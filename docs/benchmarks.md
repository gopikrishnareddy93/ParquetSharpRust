# Writer benchmarks

## Latest 6-workload benchmark suite and hot-path optimizations (`parquet` 60.3.0 / `ParquetSharp` 26.0.0 / `Parquet.Net` 6.1.0 / `Apache.Arrow` 23.0.0)

The writer benchmark suite covers six column-oriented and Arrow write workloads:

1. **`FloatTimeSeriesWrite`**: `(DateTime, int, float)` required time-series columns.
2. **`DecimalWrite`**: `decimal` (`DECIMAL(29, 3)`, `FIXED_LEN_BYTE_ARRAY(16)`).
3. **`StringBinaryWrite`**: `(string?, byte[]?)` nullable UTF-8 text and binary columns (~12.5% nulls, 20% empty values, repeated ASCII/Unicode strings).
4. **`NullablePrimitivesWrite`**: `(int?, long?, double?, bool?, DateTime?)` nullable value types (~14% nulls across 5 columns).
5. **`TemporalAndUuidWrite`**: `(DateOnly, TimeOnly, Guid, Half)` covering `DATE`, `TIME(MICROS)`, `UUID` (`FIXED_LEN_BYTE_ARRAY(16)`), and `FLOAT16` (`FIXED_LEN_BYTE_ARRAY(2)`).
6. **`ArrowRecordBatchWrite`**: `Apache.Arrow.RecordBatch` (`Int32Array`, `Int64Array`, nullable `DoubleArray`, nullable `StringArray`, nullable `BinaryArray`) written through `ParquetSharpRust.Arrow.FileWriter` vs `ParquetSharp.Arrow.FileWriter` vs `Parquet.Net`.

### Key write-path optimizations

- **In-memory column page staging with 256 MiB per-column and 1 GiB per-row-group disk spill thresholds**: Column chunks stay in memory up to 256 MiB per column and 1 GiB aggregate across the active row group, spilling to temporary files only when exceeded, eliminating per-column temporary file creation and deletion syscalls on large workloads.
- **Streaming 64-bit native reader**: `ParquetFileReader` opens files directly in Rust via positional OS reads or streams `Stream` and `RandomAccessFile` chunks on demand (with a `<= 64 KiB` tail prefetch cache for single-read footer/metadata parsing), eliminating whole-file managed `byte[]` buffering and supporting multi-GB/TB Parquet files.
- **Apache Arrow C Data Interface zero-copy bridge & single-pin UTF-8 interop arenas**: `Arrow.FileWriter` and `Arrow.FileReader` exchange flat and decimal/fixed-binary Arrow columns directly through the Arrow C Data Interface without intermediate managed array allocations, and writer/encryption initialization encodes schema and encryption metadata into single-pin contiguous UTF-8 byte arenas.
- **Binary column reader FFI & unboxed `Span<T>` batch conversion**: `ColumnReader<TValue>` and `LogicalColumnReader<TElement>` decode columns from a native binary wire format into unboxed typed buffers with batched `Span<TElement>` logical conversion and stack-allocated `UInt128` decimal decoding.
- **Direct contiguous `Decimal` writer fast-path & pooled converter staging**: `DecimalConverter` uses precomputed magnitude bounds and span-based big-endian encoding, `LogicalColumnWriter<decimal?>` writes directly to contiguous fixed-length buffers, and `LogicalColumnWriter<TElement>` uses pooled staging across custom `LogicalWriteConverterFactory` batches.
- **Lazy `FileMetaData` serialization & flat-schema `ToJson()` bypass**: `ParquetFileWriter.Close()` retains finalized metadata natively and only serializes/parses `FileMetaData` when `writer.FileMetaData` is accessed; flat `Column[]` schemas construct the Parquet schema directly without intermediate JSON serialization.
- **In-place file overwrite (`FileMode.OpenOrCreate` + `SetLength`)**: `ParquetFileWriter(string path, ...)` opens existing files with `FileMode.OpenOrCreate` and truncates to `Position` on `Flush()`/`Dispose()` (or `0` on constructor fault), avoiding Windows NTFS/Defender `FILE_OVERWRITE_IF` stalls when overwriting paths in tight loops.
- **Contiguous span writes, constant-divisor temporal loops, and native scratch reuse**:
  - Contiguous little-endian primitives (`int`, `uint`, `float`, `long`, `ulong`, `double`) are sent in a single FFI call and borrowed directly via `align_to` on little-endian targets.
  - `DateTime`, `DateOnly`, `TimeOnly`, `TimeSpan`, `Guid`, `Half`, `bool`, `decimal`, `string?`, `byte[]?`, and nullable primitives (`int?`, `long?`, `double?`, `float?`, `bool?`, `DateTime?`) use specialized loops without boxing `Nullable<T>`.
  - Native `ByteArray` and `FixedLenByteArray` writers reuse scratch `Vec` capacity across batches, use static `Bytes::new()` for empty binary values, and borrow `bool` slices directly.
  - `ArrowColumn` writes primitive (`Int32`, `UInt32`, `Int64`, `UInt64`, `Float`, `Double`, `Timestamp`, `Date32`, `Duration`) and binary (`StringArray`, `BinaryArray`) Arrow buffers directly from `PrimitiveArray<T>.Values` / `BinaryArray.ValueBuffer` without intermediate managed array materialization, and chunks nullable primitive `ArrayPool` scratch buffers in `4,096`-row batches (`~40–72 KB` peak instead of full-column `100,000`-row arrays).

### Memory diagnostics (`Allocated` vs `NativePeak`)

BenchmarkDotNet's built-in `[MemoryDiagnoser]` (`Allocated`) records **warm managed GC heap allocations** per iteration (`GC.GetAllocatedBytesForCurrentThread()`). Because `ParquetSharpRust` pins contiguous primitives directly, reuses `ArrayPool<T>.Shared` buffers in `4,096`-row chunks after warmup, and performs Parquet page encoding/compression on the Rust native heap, `Allocated` only reflects `~8–14 KB` of per-file managed wrapper objects (`ParquetFileWriter`, `FileStream`, `ColumnWriter`). Similarly, `ParquetSharp` performs its encoding on the C++ Apache Arrow `MemoryPool`.

Conversely, OS-level `Process.PrivateMemorySize64` / `WorkingSet64` is unsuitable for per-iteration benchmark deltas because OS allocators (`HeapAlloc` / `glibc malloc`), Arrow's C++ `MemoryPool`, and the .NET GC retain committed virtual memory pages in internal free lists after warmup (`0 B` delta per iteration).

To provide complete visibility across both managed and native heaps without distorting benchmark timings, `WriteBenchmark` and `--probe` report **`NativePeak`** alongside **`Allocated`**:

- **`Allocated`**: Warm managed GC heap bytes allocated per write operation (`[MemoryDiagnoser]`).
- **`NativePeak`**: Peak live bytes held on the native heap during the write operation (`ParquetSharpRust.MemoryPool.NativeMaxMemory` via a tracking `#[global_allocator]` wrapping `std::alloc::System` for Rust, `ParquetSharp.MemoryPool.GetDefaultMemoryPool().MaxMemory` for `ParquetSharp`, and `0 B` for pure-managed `Parquet.Net`).

| Workload (100k rows, Snappy) | Library | Warm GC `Allocated` | `NativePeak` (Rust / C++ Heap) |
| :--- | :--- | ---: | ---: |
| **FloatTimeSeriesWrite** | **ParquetSharpRust** | **72.73 KB** | **1.98 MB** |
| | ParquetSharp (C++) | 69.63 KB | 5.18 MB |
| | Parquet.Net | 3,146.15 KB | 0 B |
| **DecimalWrite** | **ParquetSharpRust** | **1,031.48 KB** | **6.09 MB** |
| | ParquetSharp (C++) | 2,071.71 KB | 8.98 MB |
| | Parquet.Net | 12.62 KB | 0 B |
| **StringBinaryWrite** | **ParquetSharpRust** | **135.95 KB** | **2.84 MB** |
| | ParquetSharp (C++) | 1,912.06 KB | 411.00 KB |
| | Parquet.Net | 4,839.36 KB | 0 B |
| **NullablePrimitivesWrite** | **ParquetSharpRust** | **331.08 KB** | **3.09 MB** |
| | ParquetSharp (C++) | 165.42 KB | 7.77 MB |
| | Parquet.Net | 2,709.84 KB | 0 B |
| **TemporalAndUuidWrite** | **ParquetSharpRust** | **200.91 KB** | **3.67 MB** |
| | ParquetSharp (C++) | 2,122.77 KB | 8.00 MB |
| | Parquet.Net | 7,834.94 KB | 0 B |
| **ArrowRecordBatchWrite** | **ParquetSharpRust** | **5.63 KB** | **5.40 MB** |
| | ParquetSharp (C++) | 2.21 KB | 8.00 MB |
| | Parquet.Net | 4,853.51 KB | 0 B |

### BenchmarkDotNet Results (`.NET 11.0.0`, `win-x64` & `linux-x64`)

Recorded with the [Benchmarks workflow](../.github/workflows/benchmarks.yml) configuration (`Job=InProcess`, `IterationTime=250ms`, `MinWarmupCount=3`, `MaxWarmupCount=6`, `MinIterationCount=10`, `MaxIterationCount=20`, `.NET SDK 11.0.100`, `RyuJIT x86-64-v3`, AMD EPYC 7763) across both **Windows x64 (`win-x64`)** and **Linux x64 (`linux-x64`)**.

> **Note on dictionary encoding:** Each benchmark reports a single **`ParquetSharpRust`** entry using the fastest dictionary configuration for that workload. By default, `ParquetSharpRust` disables dictionary encoding for numeric, boolean, decimal, temporal, and UUID columns and enables it for `string` and `byte[]` columns; `StringBinaryWrite` and `ArrowRecordBatchWrite` explicitly call `DisableDictionary()` for maximum write throughput. Because dictionary encoding trades CPU hashing overhead for smaller output files and lower native page buffering on low-cardinality columns, **users should evaluate their own workloads both with and without dictionary encoding** (`WriterPropertiesBuilder.EnableDictionary()` vs. `DisableDictionary()`, or per-column overloads). You can also benchmark both configurations directly via the `RustWriterTuning` benchmark class (`--filter "*RustWriterTuning*"`).

#### Windows x64 (`win-x64`, `.NET 11.0.0`)

| Workload | Rows | Codec | ParquetSharpRust (`ms`) | ParquetSharp (`ms`) | Parquet.Net (`ms`) | Rust `Allocated` | C++ `Allocated` | Parquet.Net `Allocated` | Rust `NativePeak` | C++ `NativePeak` |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **FloatTimeSeriesWrite** | 10,000 | Uncompressed | **0.907** | 2.917 | 2.497 | 72.73 KB | **69.63 KB** | 332.44 KB | **305.55 KB** | 1.30 MB |
| **FloatTimeSeriesWrite** | 10,000 | Snappy | **0.859** | 3.407 | 2.111 | 72.73 KB | **69.63 KB** | 331.97 KB | **274.50 KB** | 1.30 MB |
| **FloatTimeSeriesWrite** | 100,000 | Uncompressed | **2.460** | 9.585 | 4.177 | 72.74 KB | **69.63 KB** | 3,145.91 KB | **2.55 MB** | 5.14 MB |
| **FloatTimeSeriesWrite** | 100,000 | Snappy | **1.837** | 9.978 | 4.286 | 72.73 KB | **69.63 KB** | 3,146.15 KB | **1.98 MB** | 5.18 MB |
| **DecimalWrite** | 10,000 | Uncompressed | **1.238** | 3.014 | 4.044 | 263.46 KB | 234.71 KB | **11.55 KB** | **1.03 MB** | 1.51 MB |
| **DecimalWrite** | 10,000 | Snappy | **1.468** | 3.109 | 3.983 | 263.46 KB | 234.71 KB | **11.60 KB** | **1.01 MB** | 1.69 MB |
| **DecimalWrite** | 100,000 | Uncompressed | **7.726** | 16.368 | 30.063 | 1,031.48 KB | 2,071.71 KB | **12.52 KB** | **7.07 MB** | 7.75 MB |
| **DecimalWrite** | 100,000 | Snappy | **8.612** | 19.209 | 31.972 | 1,031.48 KB | 2,071.71 KB | **12.62 KB** | **6.09 MB** | 8.98 MB |
| **StringBinaryWrite** | 10,000 | Uncompressed | **1.609** | 2.626 | 2.490 | **135.93 KB** | 322.56 KB | 498.29 KB | 729.42 KB | **201.98 KB** |
| **StringBinaryWrite** | 10,000 | Snappy | **1.708** | 2.702 | 2.334 | **135.93 KB** | 322.56 KB | 498.32 KB | 677.40 KB | **214.29 KB** |
| **StringBinaryWrite** | 100,000 | Uncompressed | **10.867** | 13.487 | 11.134 | **135.95 KB** | 1,912.06 KB | 4,839.20 KB | 4.53 MB | **389.12 KB** |
| **StringBinaryWrite** | 100,000 | Snappy | **11.373** | 14.581 | 12.319 | **135.95 KB** | 1,912.06 KB | 4,839.36 KB | 2.84 MB | **411.00 KB** |
| **NullablePrimitivesWrite** | 10,000 | Uncompressed | **1.298** | 4.784 | 4.092 | 331.07 KB | **165.34 KB** | 298.22 KB | **451.21 KB** | 1.95 MB |
| **NullablePrimitivesWrite** | 10,000 | Snappy | **1.580** | 5.514 | 3.524 | 331.07 KB | **165.34 KB** | 297.72 KB | **400.24 KB** | 1.95 MB |
| **NullablePrimitivesWrite** | 100,000 | Uncompressed | 6.563 | 22.249 | **6.327** | 331.07 KB | **165.41 KB** | 2,758.21 KB | **3.93 MB** | 7.67 MB |
| **NullablePrimitivesWrite** | 100,000 | Snappy | **8.733** | 26.542 | 10.020 | 331.08 KB | **165.42 KB** | 2,709.84 KB | **3.09 MB** | 7.77 MB |
| **TemporalAndUuidWrite** | 10,000 | Uncompressed | **1.298** | 4.229 | 2.495 | **200.90 KB** | 285.77 KB | 801.61 KB | **928.93 KB** | 1.92 MB |
| **TemporalAndUuidWrite** | 10,000 | Snappy | **1.464** | 4.370 | 2.548 | **200.90 KB** | 285.77 KB | 801.79 KB | **856.79 KB** | 1.92 MB |
| **TemporalAndUuidWrite** | 100,000 | Uncompressed | **8.685** | 19.490 | 9.515 | **200.91 KB** | 2,122.77 KB | 7,834.71 KB | **4.91 MB** | 7.64 MB |
| **TemporalAndUuidWrite** | 100,000 | Snappy | **9.032** | 21.391 | 11.212 | **200.91 KB** | 2,122.77 KB | 7,834.94 KB | **3.67 MB** | 8.00 MB |
| **ArrowRecordBatchWrite** | 10,000 | Uncompressed | **1.882** | 5.683 | 5.927 | 5.63 KB | **2.21 KB** | 512.11 KB | **634.18 KB** | 1.97 MB |
| **ArrowRecordBatchWrite** | 10,000 | Snappy | **1.689** | 5.523 | 5.908 | 5.63 KB | **2.21 KB** | 512.22 KB | **650.01 KB** | 1.97 MB |
| **ArrowRecordBatchWrite** | 100,000 | Uncompressed | **8.058** | 25.286 | 11.366 | 5.63 KB | **2.21 KB** | 4,853.13 KB | **5.39 MB** | 7.86 MB |
| **ArrowRecordBatchWrite** | 100,000 | Snappy | **9.769** | 27.686 | 13.477 | 5.63 KB | **2.21 KB** | 4,853.51 KB | **5.40 MB** | 8.00 MB |

#### Linux x64 (`linux-x64`, `.NET 11.0.0`)

| Workload | Rows | Codec | ParquetSharpRust (`ms`) | ParquetSharp (`ms`) | Parquet.Net (`ms`) | Rust `Allocated` | C++ `Allocated` | Parquet.Net `Allocated` | Rust `NativePeak` | C++ `NativePeak` |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **FloatTimeSeriesWrite** | 10,000 | Uncompressed | **0.234** | 2.132 | 1.662 | 72.93 KB | **69.50 KB** | 332.84 KB | **305.55 KB** | 1.28 MB |
| **FloatTimeSeriesWrite** | 10,000 | Snappy | **0.218** | 1.693 | 1.168 | 72.93 KB | **69.50 KB** | 332.27 KB | **274.50 KB** | 1.28 MB |
| **FloatTimeSeriesWrite** | 100,000 | Uncompressed | **1.239** | 11.089 | 7.972 | 72.94 KB | **69.50 KB** | 3,146.25 KB | **2.55 MB** | 5.16 MB |
| **FloatTimeSeriesWrite** | 100,000 | Snappy | **0.931** | 11.069 | 6.210 | 72.94 KB | **69.50 KB** | 3,146.49 KB | **1.98 MB** | 5.20 MB |
| **DecimalWrite** | 10,000 | Uncompressed | **0.555** | 2.893 | 4.095 | 263.66 KB | 234.58 KB | **11.72 KB** | **1.03 MB** | 1.53 MB |
| **DecimalWrite** | 10,000 | Snappy | **0.753** | 2.810 | 4.066 | 263.69 KB | 234.58 KB | **11.65 KB** | **1.01 MB** | 1.71 MB |
| **DecimalWrite** | 100,000 | Uncompressed | **9.943** | 16.934 | 32.360 | 1,031.69 KB | 2,071.58 KB | **12.83 KB** | **7.07 MB** | 7.77 MB |
| **DecimalWrite** | 100,000 | Snappy | **9.779** | 17.705 | 33.273 | 1,031.69 KB | 2,071.58 KB | **12.91 KB** | **6.09 MB** | 9.00 MB |
| **StringBinaryWrite** | 10,000 | Uncompressed | **0.928** | 1.876 | 2.592 | **136.14 KB** | 322.43 KB | 498.53 KB | 729.42 KB | **218.56 KB** |
| **StringBinaryWrite** | 10,000 | Snappy | **1.067** | 1.813 | 1.952 | **136.13 KB** | 322.43 KB | 498.73 KB | 677.40 KB | **230.88 KB** |
| **StringBinaryWrite** | 100,000 | Uncompressed | **8.518** | 12.416 | 14.258 | **136.16 KB** | 1,911.93 KB | 4,839.52 KB | 4.53 MB | **446.00 KB** |
| **StringBinaryWrite** | 100,000 | Snappy | **9.583** | 12.545 | 13.876 | **136.16 KB** | 1,911.93 KB | 4,839.68 KB | 2.84 MB | **467.88 KB** |
| **NullablePrimitivesWrite** | 10,000 | Uncompressed | **0.669** | 4.187 | 2.642 | 331.27 KB | **165.21 KB** | 298.59 KB | **451.21 KB** | 1.94 MB |
| **NullablePrimitivesWrite** | 10,000 | Snappy | **0.964** | 3.836 | 2.478 | 331.27 KB | **165.21 KB** | 297.90 KB | **400.24 KB** | 1.94 MB |
| **NullablePrimitivesWrite** | 100,000 | Uncompressed | **4.953** | 22.653 | 11.667 | 331.28 KB | **165.27 KB** | 2,710.57 KB | **3.93 MB** | 7.73 MB |
| **NullablePrimitivesWrite** | 100,000 | Snappy | **8.202** | 27.135 | 12.029 | 331.28 KB | **165.28 KB** | 2,742.18 KB | **3.09 MB** | 7.83 MB |
| **TemporalAndUuidWrite** | 10,000 | Uncompressed | **0.601** | 3.793 | 2.983 | **201.10 KB** | 285.64 KB | 801.95 KB | **928.93 KB** | 1.91 MB |
| **TemporalAndUuidWrite** | 10,000 | Snappy | **0.820** | 3.928 | 2.753 | **201.10 KB** | 285.64 KB | 802.03 KB | **856.79 KB** | 1.91 MB |
| **TemporalAndUuidWrite** | 100,000 | Uncompressed | **5.028** | 19.535 | 13.436 | **201.11 KB** | 2,122.64 KB | 7,835.05 KB | **4.91 MB** | 7.66 MB |
| **TemporalAndUuidWrite** | 100,000 | Snappy | **6.786** | 21.470 | 14.976 | **201.11 KB** | 2,122.64 KB | 7,835.29 KB | **3.67 MB** | 8.02 MB |
| **ArrowRecordBatchWrite** | 10,000 | Uncompressed | **0.640** | 4.307 | 3.445 | 5.83 KB | **2.43 KB** | 512.26 KB | **634.18 KB** | 1.96 MB |
| **ArrowRecordBatchWrite** | 10,000 | Snappy | **1.008** | 4.022 | 2.777 | 5.83 KB | **2.43 KB** | 512.56 KB | **650.01 KB** | 1.96 MB |
| **ArrowRecordBatchWrite** | 100,000 | Uncompressed | **7.018** | 24.244 | 17.229 | 5.83 KB | **2.43 KB** | 4,853.47 KB | **5.39 MB** | 7.92 MB |
| **ArrowRecordBatchWrite** | 100,000 | Snappy | **10.996** | 23.447 | 16.333 | 5.83 KB | **2.43 KB** | 4,853.86 KB | **5.40 MB** | 8.02 MB |

## Current dictionary policy and historical write-path notes

`WriterPropertiesBuilder` uses **type-based library defaults**: dictionaries are
enabled by default for string and binary columns and disabled by default for all
other supported types. Explicit `EnableDictionary()` and `DisableDictionary()`
calls still override the policy globally or per column. This differs from both
ParquetSharp's global dictionary-enabled default and Parquet.Net's opt-in text
dictionary policy.

The benchmark tables below were recorded before the type-based dictionary default
and before subsequent write-side optimizations to `Flush` and `WriteBuffer` paths.
In those historical tables, `Rust` / `Rust default` rows reflect the earlier
global dictionary-enabled baseline, while `Rust no dictionary` rows reflect the
dictionary-disabled configuration now used by default for numeric and decimal
columns. To refresh the benchmark numbers on your hardware after building the
native release library (or via the on-demand [Benchmarks workflow](../.github/workflows/benchmarks.yml) in GitHub Actions), run:

```powershell
dotnet run -c Release -f net10.0 --project csharp.benchmark -- --filter '*Write.*'
```

The main benchmark classes expose a single `ParquetSharpRust()` method using the
optimal dictionary configuration for each workload (`DefaultRustDictionaryEnabled`
leaves the library default in effect for numeric/decimal/temporal/UUID workloads and
disables dictionary encoding for `StringBinaryWrite` and `ArrowRecordBatchWrite`).
`RustWriterTuning` continues to explicitly enable/disable dictionaries across all
six workloads for A/B comparison.

## Single-pass UTF-8 conversion

String conversion previously called `Encoding.UTF8.GetByteCount` and then
`GetBytes` for every non-null value. It now reserves the maximum UTF-8 byte count
for strings of up to 1,024 UTF-16 code units, encodes once, and writes the actual
length prefix. Only the bytes actually written advance the pooled buffer.
Larger strings retain the exact-size count/encode path, avoiding a worst-case
threefold capacity request for large ASCII values. No string cache, per-value
byte arrays, dictionary-policy change, or native ownership change is involved.
Unused capacity is never sent to native code; pooled arrays are still cleared
on return. This reduces encoding work, not the number of managed allocations.

Nulls, empty values, embedded NUL, supplementary characters, unpaired-surrogate
replacement, and strings around the 1,024-code-unit boundary retain reference
readback behavior. The optimization does not apply to raw binary values.

### Measured result

These measurements use the **current type-based defaults**, unlike the historical
tables later in this document. Same Windows x64 host and .NET 10, existing
nullable string/binary workload, 100,000 rows:

| Rust configuration | Codec | Before, ms | After confirmation, ms | Observed reduction |
|---|---|---:|---:|---:|
| Default (dictionary on for both columns) | Uncompressed | 16.459 | 15.191 | 7.7% |
| Default (dictionary on for both columns) | Snappy | 15.492 | 14.443 | 6.8% |
| Explicit dictionaries off | Uncompressed | 17.193 | 15.737 | 8.5% |
| Explicit dictionaries off | Snappy | 15.589 | 14.430 | 7.4% |

Managed allocation stayed at **6.19 KB/op**. In the confirmation run,
ParquetSharp measured **12.314 ms** and Parquet.Net **12.035 ms** for
100,000 rows/Snappy; Rust remains about **17% slower than ParquetSharp** for this
workload despite its much smaller managed allocation. Native allocation and
private bytes were not measured; spare capacity can change ArrayPool bucket
selection, so this is not a claim of lower process memory.

Baseline: `artifacts\benchmarks\string-baseline`, 2 warmups, 5 measurements,
1 launch, 8 Rust cases. Initial candidate:
`artifacts\benchmarks\string-single-pass`, same settings, 8 cases (default
100k/Snappy: 14.372 ms). Confirmation:
`artifacts\benchmarks\string-single-pass-confirmation`, 3 warmups,
8 measurements, 1 launch, all 16 library/configuration cases. These are
sequential exploratory runs on a virtualized host, not an interleaved A/B trial
or the full adaptive job. Results cover the existing short, repeated mixed-Unicode
strings alongside binary values, not isolated strings or every length/cardinality.
The .NET 8 Dry run in `string-single-pass-net8-smoke` exercises all 16 cases and
readback, but is not used as timing evidence.

## Scope and reproducibility

The scenarios follow the supported column-oriented writing shapes in ParquetSharp's
[`FloatTimeSeriesWrite`](https://github.com/G-Research/ParquetSharp/blob/4fd8f4d10d3cb2c506ceb3f739003cec8b1b9984/csharp.benchmark/FloatTimeSeriesWrite.cs)
and [`DecimalWrite`](https://github.com/G-Research/ParquetSharp/blob/4fd8f4d10d3cb2c506ceb3f739003cec8b1b9984/csharp.benchmark/DecimalWrite.cs).
These are independent, smaller workloads, not execution of the unchanged upstream
suite: no Arrow, nested, row-oriented, or CSV comparisons. The benchmark project
now includes **Parquet.Net 6.1.0** as a third, managed writer backend.
`StringBinaryWrite` adds a nullable UTF-8/binary workload with nulls, empty values,
non-ASCII text, and repeated values. This is an additional local workload, not
an upstream benchmark copied unchanged.

ParquetSharpRust and ParquetSharp receive the same arrays, schema, row counts, nullability,
one row group, compression, statistics, page/batch
limits, and explicit close. Float/time-series writes timestamp, object-ID INT32,
and FLOAT columns. Decimal writes precision 29, scale 3, fixed length 16.
Both use version-2 files, v2 data pages, and PLAIN fallback encoding; the reference
explicitly selects v2 pages because its default is v1 while this Rust crate
couples v2 files/pages. The original `matched-v2` reports superseded an earlier
format-mismatched run; the optimized reports retain those format settings.
All three backends receive the same input arrays, logical column types,
nullability, row counts, one row group, and Uncompressed/Snappy selection.
Parquet.Net uses the low-level async `WriteAsync` API, explicit UTC-adjusted
microsecond timestamps, and precision-29/scale-3 fixed-binary decimals. Its
decimal byte width is chosen by the library rather than forced to 16 bytes.
Its released writer emits v1 data pages, one data page per column. In 6.1.0,
dictionary encoding is only attempted for text with an explicit dictionary
encoding hint; this comparison supplies no hints, so Parquet.Net writes without
dictionaries. Its uniqueness threshold (0.8) does not by itself enable a
dictionary. In the historical runs below the native writers enabled dictionaries and used their
configured page limits and dictionary fallback behavior. Those public
options cannot reproduce the native writers' full settings. Statistics remain
enabled, and no special encoding hints are supplied.

**The three-way comparison is application-level, not exactly format-matched.**
Page version, page sizing, dictionary decisions, compression implementation,
and decimal width can affect speed, allocations, and output size. Parquet.Net
uses a FileStream and awaited writes/disposal; the other writers use their path
constructors and synchronous close. All include file creation, finalization,
flush, and disposal in timed work. Async work is awaited by BenchmarkDotNet,
not blocked behind a synchronous benchmark wrapper.

Input generation and complete ParquetSharp-reader value validation of all three
outputs happen in global setup, outside timed iterations. Timed operations
include construction, encoding, file/temporary I/O, close, disposal, and final
output size lookup. The backends need not produce equal file sizes.

Build the native release library first, then run:

Full adaptive job (all 48 cases: default Rust, dictionary-disabled Rust,
ParquetSharp, and Parquet.Net across three workloads, two row counts, and two
codecs):

```powershell
dotnet run -c Release -f net10.0 --project csharp.benchmark -- --filter '*Write.*' --artifacts artifacts\benchmarks\full-dictionary-comparison --exporters json markdown
```

`RustWithoutDictionary` explicitly disables dictionaries for that operation and
restores the benchmark's default configuration afterward. Setup independently
reads back the tuned output as well as the three original backend outputs.
The harness does not change library defaults. This job does not override BenchmarkDotNet's
adaptive warmup/measurement counts with the earlier short-job settings.

For a quicker exploratory run:

```powershell
dotnet run -c Release -f net10.0 --project csharp.benchmark -- --filter '*Write.*' --job short --warmupCount 1 --iterationCount 3 --launchCount 1 --artifacts artifacts\benchmarks\three-backend --exporters json markdown
```

Use default BenchmarkDotNet jobs for stronger statistical evidence. Reports
include managed allocation/GC counts, time, ratios, and environment metadata.
Throughput in rows/second is `RowCount / (MeanMilliseconds / 1000)`.
`MemoryDiagnoser` does not measure Rust/C++ allocations.
Parquet.Net is a benchmark-only dependency; it is not used by the production
ParquetSharpRust package. Its own dependencies include RecyclableMemoryStream;
these results are not a controlled A/B test of that component.

The project targets .NET 8, .NET 10, and .NET 11. Select `-f net8.0` or `-f net11.0` for a separate runtime comparison; do not compare runtimes as though they were an implementation-only change.

The .NET 11 target uses BenchmarkDotNet 0.16.0-preview.2 for runtime support. The .NET 8 and .NET 10 targets retain BenchmarkDotNet 0.15.8.

## Buffering and conversion changes

Conversion now writes directly into `ArrayPool<byte>.Shared` buffers; nullable
definition levels use `ArrayPool<short>.Shared`. Each synchronous logical batch
owns its leases, reuses them across chunks, and returns them with clearing on
success or failure. Nothing is retained until a logical writer happens to be
disposed. Large values can still require large pooled arrays, and the shared
pool may retain arrays; pooling does not establish a process memory bound.

Type-specialized generic conversions replace object-based scalar dispatch and
nullable boxing. Required numeric values are pinned for the call; aligned
little-endian native numeric input is borrowed during encoding, with a copy
fallback for unaligned ABI input. Timestamps use a tight conversion loop.
Decimal uses checked UInt128 rescaling, cached powers of ten, and direct
big-endian output rather than per-value BigInteger/byte-array allocation.
Native binary values share one owned `Bytes` allocation per batch rather than
copying each value independently. Native page staging reuses one tracked buffered
writer per temporary column file instead of constructing/flushing one per page.
File-backed row-group staging and its ownership/error rules remain unchanged.

**RecyclableMemoryStream:** it would be relevant if conversion still needed a
stream abstraction. This implementation removes that stream entirely, so adding
the dependency would not improve the eliminated MemoryStream/BinaryWriter path.
No direct A/B comparison against RecyclableMemoryStream is claimed. Consumers
remain free to supply their own writable stream; whole-file destination buffering
is a separate workload from the path-based benchmark here.

## Full adaptive comparison: defaults and dictionary-disabled Rust

The full .NET 10 BenchmarkDotNet DefaultJob confirmed the numeric/decimal
improvement in end-to-end writes before the default change described above; the
`RustWithoutDictionary` rows explicitly use the existing `DisableDictionary()`
option with the normal 4,096 logical buffer length.

Environment: Windows x64/Windows 11 under Hyper-V, AMD EPYC 7763, SDK 10.0.402,
runtime 10.0.13, BenchmarkDotNet 0.15.8, ParquetSharp 25.0.1, Parquet.Net 6.1.0,
Rust parquet 60.0.0. Unlike the earlier short runs, this run leaves adaptive
warmup and measurement counts at their defaults. Some cases reached 100
measurement iterations and did not attain the default precision target.
Virtualization, file I/O, outlier removal, and multimodal distributions still
limit interpretation; a full job does not remove host noise.

All 48 distinct cases have exported reports and independent output readback:

- Decimal and float: `artifacts\benchmarks\full-dictionary-comparison\results`.
- String/binary: `artifacts\benchmarks\full-dictionary-binary\results`.

The original run was interrupted after the decimal report. `--resume` preserved
that report and completed/exported float, but BenchmarkDotNet 0.15.8 then failed
with a negative remaining-case count in its Windows taskbar progress code before
exporting string/binary. String/binary was rerun separately with the identical
DefaultJob, without resume, and completed successfully. These are combined
workload reports, not one uninterrupted successful process; the failed resume
log is not treated as a successful whole-suite execution.

### Mean end-to-end time

| Workload | Rows | Codec | Rust default (ms) | Rust no dictionary (ms) | ParquetSharp (ms) | Parquet.Net (ms) |
| --- | ---: | --- | ---: | ---: | ---: | ---: |
| Float/time-series | 10,000 | Uncompressed | 4.521 | 4.627 | 2.246 | 1.180 |
| Float/time-series | 10,000 | Snappy | 4.212 | 3.807 | 2.314 | 1.293 |
| Float/time-series | 100,000 | Uncompressed | 12.532 | 8.780 | 8.893 | 3.858 |
| Float/time-series | 100,000 | Snappy | 12.280 | 6.740 | 8.946 | 3.501 |
| Decimal | 10,000 | Uncompressed | 3.539 | 2.849 | 2.828 | 2.659 |
| Decimal | 10,000 | Snappy | 3.389 | 2.859 | 2.845 | 2.661 |
| Decimal | 100,000 | Uncompressed | 19.892 | 11.918 | 14.581 | 17.571 |
| Decimal | 100,000 | Snappy | 20.280 | 11.580 | 17.416 | 19.464 |
| Nullable string/binary | 10,000 | Uncompressed | 4.296 | 4.548 | 2.193 | 1.924 |
| Nullable string/binary | 10,000 | Snappy | 3.911 | 4.574 | 2.240 | 2.016 |
| Nullable string/binary | 100,000 | Uncompressed | 15.843 | 16.716 | 12.194 | 10.386 |
| Nullable string/binary | 100,000 | Snappy | 15.138 | 15.462 | 12.346 | 12.728 |

At 100,000 rows/Snappy, disabling dictionaries reduced Rust's mean by **45.1%**
for float/time-series and **42.9%** for decimal. Tuned Rust was **24.7% below**
the default ParquetSharp float mean and **33.5% below** its decimal mean in
these application-level comparisons. Decimal was also below Parquet.Net;
Parquet.Net remained substantially faster for float. These are not
dictionary-matched claims: ParquetSharp still enables dictionaries, and
Parquet.Net has the previously documented page/schema differences.

For small files, fixed overhead remains significant: 10,000-row uncompressed
float did not improve, and 10,000-row decimal was approximately level with
ParquetSharp. Repeated string/binary did not benefit from disabling dictionaries.
The earlier file-size probes also showed that doing so makes that output
3.19x as large. Keep dictionary choice workload-specific.

### Managed allocation at 100,000 rows/Snappy

| Workload | Rust default KB/op | Rust no dictionary KB/op | ParquetSharp KB/op | Parquet.Net KB/op |
| --- | ---: | ---: | ---: | ---: |
| Float/time-series | 6.54 | 6.53 | 69.38 | 3146.42 |
| Decimal | 6.34 | 6.34 | 2071.45 | 12.76 |
| Nullable string/binary | 6.18 | 6.18 | 1911.82 | 4839.68 |

These are warmed managed allocations, not private bytes or native heap usage.
The full run did not remeasure private bytes; the cold-process snapshots below
remain separate evidence. Full JSON/CSV/Markdown reports include per-case errors,
standard deviations, sample counts, GC counts, and environment information.

## Earlier short three-backend local measurements

Reports: `artifacts\benchmarks\three-backend\results`. Windows x64 under Hyper-V,
AMD EPYC 7763, .NET SDK 10.0.402/runtime 10.0.13, BenchmarkDotNet 0.15.8,
ParquetSharp 25.0.1, Parquet.Net 6.1.0, and Rust parquet 60.0.0.
One launch, one warmup, and three measured iterations per case. All 36 cases
completed, including full readback of each backend's output in setup.
A separate 36-case Dry run under .NET 8.0.32 also completed; that is execution/
readback coverage, not warmed .NET 8 timing evidence.

### End-to-end mean time

| Workload | Rows | Codec | ParquetSharpRust (ms) | ParquetSharp (ms) | Parquet.Net (ms) |
| --- | ---: | --- | ---: | ---: | ---: |
| Float/time-series | 10,000 | Uncompressed | 4.801 | 2.309 | 1.446 |
| Float/time-series | 10,000 | Snappy | 4.088 | 2.478 | 1.466 |
| Float/time-series | 100,000 | Uncompressed | 14.211 | 9.733 | 4.603 |
| Float/time-series | 100,000 | Snappy | 12.573 | 11.123 | 4.114 |
| Decimal | 10,000 | Uncompressed | 3.800 | 2.601 | 3.019 |
| Decimal | 10,000 | Snappy | 3.574 | 2.720 | 6.428 |
| Decimal | 100,000 | Uncompressed | 22.204 | 15.455 | 17.893 |
| Decimal | 100,000 | Snappy | 21.703 | 17.894 | 19.554 |
| Nullable string/binary | 10,000 | Uncompressed | 4.141 | 2.243 | 2.163 |
| Nullable string/binary | 10,000 | Snappy | 4.459 | 2.244 | 3.496 |
| Nullable string/binary | 100,000 | Uncompressed | 15.591 | 12.037 | 11.791 |
| Nullable string/binary | 100,000 | Snappy | 16.337 | 12.598 | 11.333 |

### Managed allocation

At 100,000 rows/Snappy, warmed managed allocations per operation:

| Workload | ParquetSharpRust (KB) | ParquetSharp (KB) | Parquet.Net (KB) |
| --- | ---: | ---: | ---: |
| Float/time-series | 6.54 | 69.38 | 3146.45 |
| Decimal | 6.34 | 2071.45 | 12.80 |
| Nullable string/binary | 6.18 | 1911.82 | 4839.68 |

KB is 1,024 bytes. Parquet.Net has the lowest observed mean for float/time-series
and 100,000-row string/binary, while ParquetSharp has the lowest decimal mean.
ParquetSharpRust has the lowest warmed managed allocation in every measured
case. The 10,000-row Snappy decimal Parquet.Net sample is especially noisy:
6.428 ms mean, 2.981 ms standard deviation, and 7.857 ms median. These short,
virtualized-host results have wide confidence intervals; do not extrapolate a
universal ranking or attribute differences solely to managed versus native code.
The output-policy differences above are part of this application-level comparison.

### Cold-process private memory and file sizes

Each cell below is a separate process, one cold write of 100,000 rows/Snappy,
measured after disposal. These are not warmed BenchmarkDotNet memory readings
and not repeated-sample bounds.

| Workload | ParquetSharpRust private MiB | ParquetSharp private MiB | Parquet.Net private MiB |
| --- | ---: | ---: | ---: |
| Float/time-series | 13.17 | 11.04 | 18.59 |
| Decimal | 14.32 | 12.89 | 17.43 |
| Nullable string/binary | 16.69 | 20.29 | 41.95 |

| Workload | ParquetSharpRust file bytes | ParquetSharp file bytes | Parquet.Net file bytes |
| --- | ---: | ---: | ---: |
| Float/time-series | 628319 | 622456 | 484760 |
| Decimal | 861388 | 847555 | 677636 |
| Nullable string/binary | 140012 | 244095 | 411361 |

Private memory includes managed and native heaps, stacks, runtime overhead, and
retained pools. It is neither cumulative allocation nor peak private bytes.
Parquet.Net's smaller float/decimal files and larger string/binary file illustrate
that identical input values do not imply identical encoding work or output size.

## Applying Parquet.Net learnings to our flow

The most important finding is **avoid building dictionaries that do not pay for
themselves**. Inspection of the released 6.1.0
[`WritingColumn.Pack`](https://github.com/aloneguid/parquet-dotnet/blob/c179d97bd2549b5f44a9241e729f869d4947ee59/src/Parquet/WritingColumn.cs)
shows that it skips dictionaries for numeric/decimal/binary types and only
attempts a text dictionary when explicitly requested. This corrects the assumption
that its default uniqueness threshold automatically selects dictionaries.
Our native encoder instead starts with dictionary encoding and may later fall
back after spending time building it.

The independent `RustWriterTuning` benchmark applies that learning using the
existing `DisableDictionary()` option, and separately tests 4,096 versus 65,536
logical buffer lengths. It writes the same 100,000-row Snappy workloads, retains
our timestamp/decimal schemas, v2 pages, statistics, and file-backed ownership,
and performs complete independent readback in setup. Dictionary selection is
an intentional output-encoding change, not a transparent conversion optimization.
No Parquet.Net implementation code is incorporated into the library.

```powershell
dotnet run -c Release -f net10.0 --project csharp.benchmark -- --filter '*RustWriterTuning*' --job short --warmupCount 3 --iterationCount 8 --launchCount 1 --artifacts artifacts\benchmarks\tuning-confirmation --exporters json markdown
dotnet run --no-build -c Release -f net10.0 --project csharp.benchmark -- --probe float rust 100000 false 4096
```

The optional final probe arguments select Rust dictionary enablement and logical
buffer length. Omit them to retain the normal defaults. Use `*Write.*` for the
original three-backend comparison; `*` now includes the tuning suite too.

### Results

Reports: `artifacts\benchmarks\tuning-confirmation\results`, same .NET 10.0.13/
Windows x64 Hyper-V environment as above, one launch, three warmups, eight
measured iterations (BenchmarkDotNet removed some outliers). An earlier
five-iteration run in `tuning-baseline` also showed a strong numeric/decimal
benefit from disabling dictionaries, but did not establish a consistent batch
size or string/binary improvement.

| Workload | Dictionary | Buffer length | Mean (ms) | StdDev (ms) | Managed KB/op |
| --- | --- | ---: | ---: | ---: | ---: |
| Float/time-series | Enabled | 4096 | 13.070 | 0.6773 | 6.54 |
| Float/time-series | Disabled | 4096 | 6.410 | 0.1395 | 6.54 |
| Float/time-series | Enabled | 65536 | 15.099 | 0.9114 | 6.54 |
| Float/time-series | Disabled | 65536 | 7.220 | 0.2857 | 6.54 |
| Decimal | Enabled | 4096 | 22.273 | 1.0387 | 6.34 |
| Decimal | Disabled | 4096 | 11.323 | 0.3141 | 6.34 |
| Decimal | Enabled | 65536 | 22.799 | 0.3739 | 6.34 |
| Decimal | Disabled | 65536 | 12.327 | 0.3559 | 6.34 |
| Nullable string/binary | Enabled | 4096 | 14.743 | 0.1503 | 6.18 |
| Nullable string/binary | Disabled | 4096 | 15.121 | 0.1449 | 6.18 |
| Nullable string/binary | Enabled | 65536 | 17.973 | 0.3137 | 6.18 |
| Nullable string/binary | Disabled | 65536 | 18.425 | 0.2548 | 6.18 |

At the existing 4,096 buffer length, disabling dictionaries reduced mean time
about **51% for float/time-series** and **49% for decimal** in the confirmation
run. It did not help the repeated string/binary workload. File-size probes with
the same data and settings show why this must not be a blanket recommendation:

| Workload | Dictionary enabled bytes | Dictionary disabled bytes | Change |
| --- | ---: | ---: | --- |
| Float/time-series | 628319 | 484695 | 22.9% smaller |
| Decimal | 861388 | 719478 | 16.5% smaller |
| Nullable string/binary | 140012 | 446453 | 3.19x as large |

The larger logical buffer did not produce a reproducible win and consistently
hurt string/binary. It also increased cold conversion-buffer allocation: in
single fresh-process probes, decimal managed allocation rose from 141144 to
2107152 bytes. Warmed MemoryDiagnoser figures obscure that first pool rent.
Keep the existing buffer size; do not copy Parquet.Net's full-column materialization
or assume fewer FFI calls always win.

These are controlled comparisons of our writer's configuration, not new
dictionary-matched comparisons against the other libraries. Earlier ParquetSharp
results used dictionaries and Parquet.Net used different page/decimal settings;
the tuned numbers must not be presented as proof of general superiority over
either backend. Native ownership and page version are unchanged. Public dictionary
defaults were subsequently updated as described at the top of this document.

For high-cardinality numeric/decimal data, the opt-in application flow is:

```csharp
using ParquetSharpRust;

using var builder = new WriterPropertiesBuilder()
    .Compression(Compression.Snappy)
    .DisableDictionary();
using var properties = builder.Build();
using var file = new ParquetFileWriter(
    "measurements.parquet",
    new Column[] { new Column<float>("value") },
    properties);
using var group = file.AppendRowGroup();
using var values = group.NextColumn().LogicalWriter<float>();
values.WriteBatch(new float[] { 0.125f, 0.75f, 0.375f });
file.Close();
```

This is workload-specific tuning, not a new automatic policy. The production
default at the time remained dictionary-enabled for compatibility; it has since
been replaced by the type-based policy described above. Do not disable dictionaries
globally just because a column is numeric: repetition patterns, codecs, and read
requirements matter. Per-column/adaptive policy needs separate API and streaming
semantics decisions; no full-row-group pre-scan or buffering has been introduced.

## Earlier optimized two-backend measurements

Final reports: `artifacts\benchmarks\pooled-final\results`. The same Windows x64
Hyper-V host, SDK 10.0.402, runtime 10.0.13, ParquetSharp 25.0.1, and parquet
60.0.0 are used. This run explicitly targets `net10.0`; the historical baseline
also executed on .NET 10, through roll-forward. All 24 cases completed with
full output readback in setup. One launch, one warmup, and three measured
iterations are still short samples, with wide confidence intervals. A separate
24-case Dry run under the actual .NET 8.0.32 runtime verified workload execution
and readback, not warmed .NET 8 performance.

| Workload | Rows | Codec | Rust mean (ms) | ParquetSharp mean (ms) | Rust managed KB/op | Reference managed KB/op |
| --- | ---: | --- | ---: | ---: | ---: | ---: |
| Float/time-series | 10,000 | Uncompressed | 4.263 | 2.279 | 6.53 | 69.38 |
| Float/time-series | 10,000 | Snappy | 5.487 | 2.189 | 6.53 | 69.38 |
| Float/time-series | 100,000 | Uncompressed | 12.825 | 9.650 | 6.54 | 69.38 |
| Float/time-series | 100,000 | Snappy | 13.443 | 9.320 | 6.54 | 69.38 |
| Decimal | 10,000 | Uncompressed | 3.444 | 2.479 | 6.34 | 234.45 |
| Decimal | 10,000 | Snappy | 3.385 | 2.710 | 6.34 | 234.45 |
| Decimal | 100,000 | Uncompressed | 20.227 | 16.023 | 6.34 | 2071.45 |
| Decimal | 100,000 | Snappy | 21.389 | 17.622 | 6.34 | 2071.45 |
| Nullable string/binary | 10,000 | Uncompressed | 4.434 | 2.488 | 6.17 | 322.32 |
| Nullable string/binary | 10,000 | Snappy | 4.724 | 2.120 | 6.17 | 322.32 |
| Nullable string/binary | 100,000 | Uncompressed | 15.776 | 12.657 | 6.18 | 1911.82 |
| Nullable string/binary | 100,000 | Snappy | 16.309 | 12.499 | 6.18 | 1911.82 |

The pooled implementation allocates less managed memory than the reference in
every measured case, but is still slower end-to-end. At 100,000 rows/Snappy,
float/time-series managed allocation is about 91% lower and decimal/string-binary
about 99.7% lower than the reference. Decimal latency dropped from the historical
60.689 ms to 21.389 ms (about 2.8x), but the reference in this final run is
17.622 ms. Float latency is 13.443 ms versus the original 14.255 ms; this small
cross-run difference should not be overinterpreted.

Intermediate `pooled-modern` and `pooled-modern-batch` reports isolate development
steps. The tight timestamp/decimal batch loops reduced their observed means,
while changing native page-buffer lifetime did not establish a reliable latency
win over the immediately preceding run. These short runs do not prove causality
for individual changes or a universal allocation/latency advantage. The managed
allocation results exclude pool cold-start costs and Rust/C++ heap allocation;
they do not imply lower total/native memory.

## Original local measurements (before optimization)

Windows x64, Windows 11 25H2 under Hyper-V, AMD EPYC 7763, 16 logical CPUs,
.NET SDK 10.0.402, runtime 10.0.13, BenchmarkDotNet 0.15.8. Projects then targeted
net8.0 but that historical execution used `DOTNET_ROLL_FORWARD=Major`, not an actual
.NET 8 runtime. Baseline NuGet is ParquetSharp **25.0.1**, not the unavailable
25.0.1.1 project version from the pinned source. Rust uses parquet 60.0.0.

One launch, one warmup, and three measured iterations per case; all 16 cases
completed and both outputs were validated. This is a short virtualized-host
sample with wide confidence intervals, not a general performance guarantee.

| Workload | Rows | Codec | Rust mean (ms) | ParquetSharp mean (ms) | Rust managed KB/op | Reference managed KB/op |
| --- | ---: | --- | ---: | ---: | ---: | ---: |
| Float/time-series | 10,000 | Uncompressed | 4.445 | 2.106 | 401.01 | 69.38 |
| Float/time-series | 10,000 | Snappy | 4.897 | 2.378 | 401.01 | 69.38 |
| Float/time-series | 100,000 | Uncompressed | 14.367 | 8.868 | 3,919.29 | 69.38 |
| Float/time-series | 100,000 | Snappy | 14.255 | 9.360 | 3,919.29 | 69.38 |
| Decimal | 10,000 | Uncompressed | 7.531 | 2.639 | 2,443.51 | 234.45 |
| Decimal | 10,000 | Snappy | 7.552 | 2.822 | 2,443.51 | 234.45 |
| Decimal | 100,000 | Uncompressed | 55.438 | 15.346 | 24,250.23 | 2,071.45 |
| Decimal | 100,000 | Snappy | 60.689 | 17.157 | 24,251.12 | 2,071.45 |

KB is 1,024 bytes. At 100,000 rows with Snappy, float/time-series throughput is
approximately 7.02 million rows/s versus 10.68 million; decimal is 1.65 million
versus 5.83 million. That implementation lost on both steady-state latency and
managed allocation. Logical conversion buffers/boxing and exact BigInteger
decimal conversion added allocations; native chunk staging added disk I/O.
These numbers describe the historical baseline, not the pooled implementation.

## Remaining latency diagnosis

Run phase diagnostics independently of BenchmarkDotNet:

```powershell
dotnet run --no-build -c Release -f net10.0 --project csharp.benchmark -- --diagnose float rust 100000
dotnet run --no-build -c Release -f net10.0 --project csharp.benchmark -- --diagnose float reference 100000
dotnet run --no-build -c Release -f net10.0 --project csharp.benchmark -- --diagnose decimal rust 100000
```

This mode warms the selected backend five times, then records five writes with
timestamp and current-thread allocation checkpoints. Diagnostic instrumentation
is disabled during normal benchmarks. Phase times include progression: requesting
the next column closes the previous encoder, and `close` finalizes the last
encoder, appends staged column files, writes the footer, and flushes the sink.
They are not isolated native CPU or disk-I/O measurements, do not include final
disposal/size lookup, and should not be substituted for BenchmarkDotNet totals.

A final local Snappy/100,000-row diagnostic showed float/time-series timestamp
conversion/progression around 1.82 ms versus 1.06 ms, INT32 around 1.83 ms versus
1.10 ms, and close around 4.77 ms versus 2.39 ms. Decimal close was around 3.27 ms
versus 0.80 ms. These short diagnostics identify remaining progression/finalization
overhead; they do not prove that all of it is temporary-file I/O. Native encoder,
dictionary, compression, and staging attribution requires deeper native profiling.
The five-warmup decimal phase also has different JIT/warmup behavior from the
longer BenchmarkDotNet run, so its timing is not evidence of a latency win.

## Process/native memory methodology

Run each probe in a fresh process, not four probes inside one application:

```powershell
dotnet run --no-build -c Release -f net10.0 --project csharp.benchmark -- --probe float rust 100000
dotnet run --no-build -c Release -f net10.0 --project csharp.benchmark -- --probe float reference 100000
dotnet run --no-build -c Release -f net10.0 --project csharp.benchmark -- --probe decimal rust 100000
dotnet run --no-build -c Release -f net10.0 --project csharp.benchmark -- --probe decimal reference 100000
dotnet run --no-build -c Release -f net10.0 --project csharp.benchmark -- --probe float parquetnet 100000
dotnet run --no-build -c Release -f net10.0 --project csharp.benchmark -- --probe decimal parquetnet 100000
dotnet run --no-build -c Release -f net10.0 --project csharp.benchmark -- --probe binary parquetnet 100000
```

Probes initialize only the common input and run only the requested backend.
Their JSON records file size, cold elapsed time, total managed allocations,
process peak working set, and private bytes after the write. Cold time includes
JIT/loading and must not replace warmed BenchmarkDotNet latency comparisons.
Process memory includes runtime, input arrays, managed/native heaps, loaded
libraries, and file buffers; it is **not** isolated native heap usage and cannot
be obtained by subtracting total allocated managed bytes.
`binary` selects the nullable string/binary workload; all three backend selectors
(`rust`, `reference`, `parquetnet`) are supported for each probe workload.
Private bytes are process-private committed memory after the operation, not
cumulative allocation or peak private bytes. Managed heap memory contributes
to private bytes: the two numbers overlap and must not be added together.

The following are **historical pre-optimization** probe samples, not memory
measurements of the current pooled implementation:

| Workload/backend | Rows | File bytes | Peak working set (bytes) | Private bytes after write |
| --- | ---: | ---: | ---: | ---: |
| Float/Rust | 100,000 | 628,319 | 35,954,688 | 15,843,328 |
| Float/reference | 100,000 | 622,456 | 38,715,392 | 12,087,296 |
| Decimal/Rust | 100,000 | 861,388 | 55,611,392 | 29,339,648 |
| Decimal/reference | 100,000 | 847,555 | 43,761,664 | 14,196,736 |

These are single cold-process samples and do not establish a memory bound.
For native-only attribution, profile each process separately with a native heap
profiler; for scaling, repeat at increasing row counts and controlled page/
dictionary limits while sampling temporary-directory usage. The writer stores
encoded row-group chunks on temporary disk, not all in managed memory, but the
active encoder/dictionary and individual large variable-width values can grow.
