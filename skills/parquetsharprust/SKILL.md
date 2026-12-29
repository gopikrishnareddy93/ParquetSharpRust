---
name: parquetsharprust
description: Guide for reading, writing, inspecting, and performance-tuning Apache Parquet files in .NET with ParquetSharpRust (backed by the Rust parquet crate). Use when selecting between Arrow, logical/physical column, and row-oriented APIs, configuring encodings/compression/encryption, avoiding FFI/disposal pitfalls, or running closed-loop tuning with ParquetInspector, ParquetTuningAdvisor, and live writer/reader telemetry.
version: 0.12.0
---

# ParquetSharpRust Agent Skill

`ParquetSharpRust` brings the official Apache Parquet Rust engine (`parquet` crate `60.3.0`) to .NET behind a `ParquetSharp`-compatible C# API over a memory-safe C ABI.

- **Assembly & Root Namespace:** `ParquetSharpRust`
- **Sub-namespaces:** `ParquetSharpRust.Arrow`, `ParquetSharpRust.RowOriented`, `ParquetSharpRust.Schema`, `ParquetSharpRust.Encryption`, `ParquetSharpRust.IO`
- **Target Frameworks:** `net8.0`, `net10.0`, `net11.0` (`IsAotCompatible` and `IsTrimmable` enabled).
- **Deployment:** The single NuGet package bundles native libraries in `runtimes/<rid>/native/` for `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `linux-musl-x64`, `linux-musl-arm64`, and `osx-arm64`. Match the target process architecture and Linux libc. Native debug symbols live in the matching release's `ParquetSharpRust-native-symbols-<version>.zip`, not in the managed `.snupkg`.
- **Cancellation:** Existing managed signatures remain available. Pass a `CancellationToken` to reader constructors for metadata, `RowGroupReader.Column` for scans, the existing Arrow batch reader, token-aware writer operations, or `ParquetInspector.Inspect`. These are cooperative checkpoints, not new async I/O APIs. Retry canceled reads, but discard a writer and its partial output if a write or flush was interrupted.

---

## 1. API Selection Decision Matrix

Choose the highest-level API that matches your data representation and performance goals:

| Workload / Data Shape | Recommended API Surface | Why & Key Tuning Knobs |
| :--- | :--- | :--- |
| **Columnar analytics, DataFrames, Arrow pipelines, or nested lists/structs/maps** | `ParquetSharpRust.Arrow.FileWriter` & `ParquetSharpRust.Arrow.FileReader` | Reads/writes `Apache.Arrow.RecordBatch` and `Table` directly without intermediate C# object materialization. Supports `ArrowWriterPropertiesBuilder.StoreSchema()`, `ArrowReaderProperties.BatchSize`, dictionary reads (`SetReadDictionary`), `StringView`/`BinaryView`, and `INT96` timestamp coercion. |
| **Typed C# arrays / `ReadOnlySpan<T>` without an `Apache.Arrow` dependency** | `ParquetFileWriter` / `ParquetFileReader` with `LogicalColumnWriter<T>` / `LogicalColumnReader<T>` | Zero-boxing generic conversion loops for primitives, `Nullable<T>`, `DateTime`, `DateOnly`, `TimeOnly`, `DateTimeNanos`, `TimeSpanNanos`, ` decimal`, `Guid`, `Half`, `string`, `byte[]`, and `Nested<T>`. Tune `WriterPropertiesBuilder.WriteBatchSize(int)`. |
| **Low-level physical buffers or custom Dremel repetition/definition levels** | `ColumnWriter<TValue>` & `ColumnReader<TValue>` | Direct span writes/reads over physical types (`bool`, `int`, `long`, `Int96`, `float`, `double`, `ByteArray`, `FixedLenByteArray`) with explicit `defLevels` and `repLevels` spans. |
| **Ergonomic POCO classes, structs, or `ValueTuple` streams** | `ParquetSharpRust.RowOriented.ParquetFile.CreateRowWriter<T>` & `CreateRowReader<T>` | Maps flat classes/structs via `[MapToColumn("name")]` and `[ParquetDecimalScale(scale, precision)]` or `ValueTuple` (arities 1–7) over the logical column engine. |
| **Semi-structured JSON / Parquet 2.11 `VARIANT`** | `RowGroupWriter.WriteVariant` & `RowGroupReader.ReadVariant` (`VariantValue`) | Supports both unshredded and typed-shredded Variant groups (`LogicalType.Variant()`). |

### Recipe A: Apache Arrow `RecordBatch` Streaming (`ParquetSharpRust.Arrow`)

```csharp
using System.IO;
using System.Threading.Tasks;
using Apache.Arrow;
using Apache.Arrow.Types;
using ParquetSharpRust;
using ParquetSharpRust.Arrow;

// 1. Write RecordBatches
var arrowSchema = new Apache.Arrow.Schema(
    new[]
    {
        new Field("timestamp_ms", TimestampType.Default, nullable: false),
        new Field("sensor_id", StringType.Default, nullable: false),
        new Field("reading", DoubleType.Default, nullable: true)
    },
    metadata: null);

using var writerPropsBuilder = new WriterPropertiesBuilder()
    .Compression(Compression.Zstd)
    .Encoding("timestamp_ms", Encoding.DeltaBinaryPacked)
    .DisableDictionary("timestamp_ms")
    .Encoding("reading", Encoding.Alp)
    .DisableDictionary("reading");
using var writerProps = writerPropsBuilder.Build();
using var arrowWriterProps = new ArrowWriterPropertiesBuilder().StoreSchema().Build();

using (var output = File.Create("telemetry.parquet"))
using (var writer = new FileWriter(output, arrowSchema, writerProps, arrowWriterProps))
{
    writer.WriteRecordBatch(batch, chunkSize: 262_144);
    writer.Close(); // Always call Close() explicitly
}

// 2. Read RecordBatches (with optional row-group & column projection)
var readerProps = new ArrowReaderProperties { BatchSize = 65_536 };
using var reader = new FileReader("telemetry.parquet", arrowProperties: readerProps);
using IArrowArrayStream batchStream = reader.GetRecordBatchReader(
    rowGroups: null,        // null = all row groups
    columns: new[] { 0, 2 } // leaf Parquet column indices from reader.SchemaManifest
);

while (await batchStream.ReadNextRecordBatchAsync() is { } recordBatch)
{
    using (recordBatch)
    {
        // Process batch
    }
}
```

### Recipe B: Typed Columnar Arrays (`LogicalColumnWriter<T>` / `LogicalColumnReader<T>`)

```csharp
using System;
using ParquetSharpRust;

var columns = new Column[]
{
    new Column<DateTime>("timestamp"),
    new Column<long>("device_id"),
    new Column<double?>("value")
};

using var props = new WriterPropertiesBuilder()
    .Compression(Compression.Zstd)
    .Encoding("timestamp", Encoding.DeltaBinaryPacked)
    .Encoding("device_id", Encoding.DeltaBinaryPacked)
    .Encoding("value", Encoding.Alp)
    .WriteBatchSize(16_384)
    .Build();

// Write
using (var writer = new ParquetFileWriter("metrics.parquet", columns, props))
{
    using var rowGroup = writer.AppendRowGroup();
    using (var tsWriter = rowGroup.NextColumn().LogicalWriter<DateTime>())
    {
        tsWriter.WriteBatch(timestampsSpan);
    }
    using (var idWriter = rowGroup.NextColumn().LogicalWriter<long>())
    {
        idWriter.WriteBatch(deviceIdsSpan);
    }
    using (var valWriter = rowGroup.NextColumn().LogicalWriter<double?>())
    {
        valWriter.WriteBatch(valuesSpan);
    }
    rowGroup.Close();
    writer.Close();
}

// Read
using (var reader = new ParquetFileReader("metrics.parquet"))
{
    for (int rgIndex = 0; rgIndex < reader.FileMetaData.NumRowGroups; ++rgIndex)
    {
        using var rg = reader.RowGroup(rgIndex);
        int numRows = checked((int)rg.MetaData.NumRows);

        using var tsReader = rg.Column(0).LogicalReader<DateTime>();
        DateTime[] timestamps = tsReader.ReadAll(numRows);

        using var valReader = rg.Column(2).LogicalReader<double?>();
        double?[] values = valReader.ReadAll(numRows);
    }
    reader.Close();
}
```

### Recipe C: Row-Oriented POCOs & Tuples (`ParquetSharpRust.RowOriented`)

```csharp
using ParquetSharpRust;
using ParquetSharpRust.RowOriented;

public sealed class OrderRow
{
    [MapToColumn("order_id")]
    public long OrderId { get; set; }

    [MapToColumn("amount")]
    [ParquetDecimalScale(scale: 2, precision: 12)]
    public decimal Amount { get; set; }
}

using var props = new WriterPropertiesBuilder()
    .Compression(Compression.Zstd)
    .EnableStoreDecimalAsInteger()
    .Build();

using (var rowWriter = ParquetFile.CreateRowWriter<OrderRow>("orders.parquet", props))
{
    rowWriter.WriteRows(orders);
    rowWriter.Close();
}

using (var rowReader = ParquetFile.CreateRowReader<OrderRow>("orders.parquet"))
{
    for (int rg = 0; rg < rowReader.FileMetaData.NumRowGroups; ++rg)
    {
        OrderRow[] rows = rowReader.ReadRows(rg);
    }
}
```

---

## 2. Closed-Loop Agent Performance Tuning Workflow

Instead of guessing Parquet writer settings, run a closed-loop inspection and tuning pass using `ParquetInspector`, `ParquetTuningAdvisor`, and runtime telemetry.

### Step 1: Inspect a Sample Dataset or Existing File

- **From an in-memory `Apache.Arrow.RecordBatch` sample (fastest before writing files):**
  ```csharp
  ParquetTuningReport advisorReport = ParquetTuningAdvisor.AnalyzeSample(
      sampleBatch,
      goal: TuningGoal.Balanced); // Balanced | MaxWriteThroughput | MinFileSize | FastSelectiveReads | LowMemory
  ```
- **From an existing Parquet file, `Stream`, `ParquetFileReader`, or `FileMetaData`:**
  ```csharp
  // Privacy-safe by default: omits file paths, key-value metadata values, and min/max data values
  ParquetFileInspectionReport inspection = ParquetInspector.Inspect(
      "sample.parquet",
      new ParquetInspectionOptions
      {
          IncludeColumnStatisticsValues = false,
          IncludeKeyValueMetadata = false,
          IncludePageIndexSummary = true
      });

  ParquetTuningReport advisorReport = ParquetTuningAdvisor.Analyze(
      inspection,
      goal: TuningGoal.Balanced);
  ```

### Step 2: Apply Tuning Recommendations or Generate Builder C# Code

- **Apply directly at runtime to `WriterPropertiesBuilder` and `ReaderProperties`:**
  ```csharp
  using var builder = new WriterPropertiesBuilder();
  advisorReport.ApplyTo(builder); // Applies file-wide settings first, then per-column overrides deterministically
  using WriterProperties tunedWriterProps = builder.Build();

  using var readerProps = ReaderProperties.GetDefaultReaderProperties();
  advisorReport.ApplyTo(readerProps);
  ```
- **Emit copy-pasteable C# builder calls or JSON diagnostics:**
  ```csharp
  string builderCode = advisorReport.ToCSharpBuilderCode("builder");
  string tuningJson = advisorReport.ToJson(indented: true);
  string inspectionJson = inspection.ToJson(indented: true);
  ```

### Step 3: Understand the Deterministic Advisor Rules (`PSR_TUNE_001`–`PSR_TUNE_007`)

| Rule Code | Constant | Trigger Condition | Recommended Builder Action |
| :--- | :--- | :--- | :--- |
| **`PSR_TUNE_001`** | `ParquetTuningAdvisor.RuleUnproductiveDictionary` | Column has dictionary enabled, but `>= 25%` (`>= 50%` high severity) of data pages fell back to `PLAIN` (or sample string cardinality is `>= 80%` unique). | `builder.DisableDictionary("col");` (or `builder.DictionaryPagesizeLimit(2097152);` when `Goal == MinFileSize` and fallback `< 50%`). |
| **`PSR_TUNE_002`** | `ParquetTuningAdvisor.RuleFloatingPointEncoding` | `FLOAT` or `DOUBLE` column uses `PLAIN` encoding without dictionary dominance. | `builder.DisableDictionary("col");` + `builder.Encoding("col", Encoding.Alp);` (`Balanced` / `MinFileSize` / `LowMemory`) or `Encoding.ByteStreamSplit` (`MaxWriteThroughput` / `FastSelectiveReads`). |
| **`PSR_TUNE_003`** | `ParquetTuningAdvisor.RuleMonotonicOrTemporalDeltaEncoding` | `INT32` or `INT64` column is temporal (`Date`, `Time`, `Timestamp`), sorted (`BoundaryOrder.Ascending`/`Descending`), or an ID/sequence column using `PLAIN`/fallback. | `builder.DisableDictionary("col");` + `builder.Encoding("col", Encoding.DeltaBinaryPacked);` |
| **`PSR_TUNE_004`** | `ParquetTuningAdvisor.RuleDecimalStorageWidth` | `DECIMAL(precision, scale)` with `1 <= precision <= 18` is stored as `FIXED_LEN_BYTE_ARRAY` or `BYTE_ARRAY`. | `builder.EnableStoreDecimalAsInteger();` (stores precision `1..9` as `INT32` and `10..18` as `INT64`). |
| **`PSR_TUNE_005`** | `ParquetTuningAdvisor.RuleRowGroupSizing` | Row groups are undersized (`< 16 MiB` uncompressed), oversized (`> 512 MiB`), or wide schemas (`>= 32` columns) produce tiny column chunks (`< 256 KiB`). | `builder.MaxRowGroupLength(recommendedRows);` + `builder.WriteBatchSize(recommendedBatch);` (plus `readerProperties` buffer sizing for `LowMemory` / `FastSelectiveReads`). |
| **`PSR_TUNE_006`** | `ParquetTuningAdvisor.RulePointLookupIndexAndBloomFilter` | Case A: Low-cardinality dictionary column has a Bloom filter. Case B: High-cardinality key/UUID/ID column lacks Bloom filter or Page Index under `FastSelectiveReads` / `Balanced`. | Case A: `builder.DisableBloomFilter("col");`<br>Case B: `builder.EnableBloomFilter("col"); builder.BloomFilterNdv("col", ndv); builder.EnableWritePageIndex();` |
| **`PSR_TUNE_007`** | `ParquetTuningAdvisor.RuleCodecSelection` | Column is `Uncompressed` (`>= 4 KiB`), uses slow legacy `Gzip`/`Brotli`, or codec mismatches the chosen `TuningGoal`. | `builder.Compression("col", Compression.Zstd);` (`Balanced`/`MinFileSize`), `Compression.Snappy` (`MaxWriteThroughput`/`LowMemory`), or `Compression.Lz4` (`FastSelectiveReads`). |

### Step 4: Verify with Live Writer/Reader Telemetry & Memory Counters

1. **Live Active Row-Group Sizing & Native Memory Estimates:**
   - Active writers (`ParquetFileWriter`, `RowGroupWriter`, `Arrow.FileWriter`) expose live Rust writer state:
     - `InProgressRows`: Number of rows buffered in the current row group.
     - `EstimatedInProgressBytes` (and `RowGroupWriter.TotalBytesWritten` / `TotalCompressedBytes`): Estimated encoded size of the active row group if flushed now. Use this to flush row groups dynamically at a target byte size (e.g., `64–128 MiB`) rather than guessing row counts on variable-width schemas.
     - `EstimatedMemoryBytes`: Estimated native + managed buffer and dictionary memory held by active column writers.
2. **Per-Session Metrics Snapshots (`GetMetricsSnapshot()`):**
   - Call `writer.GetMetricsSnapshot()` (`WriterMetricsSnapshot`) or `reader.GetMetricsSnapshot()` (`ReaderMetricsSnapshot`) to inspect `TotalRowsWritten`, `RowGroupsFlushed`, `TotalUncompressedBytes`, `TotalCompressedBytes`, `FfiWriteCalls`, `ManagedStreamCallbacks`, `ManagedStreamBytesWritten`, `TotalFlushDuration`, and `PeakEstimatedNativeMemoryBytes`.
   - High `FfiWriteCalls` relative to `TotalRowsWritten` indicates `WriteBatchSize` or caller batch slices are too small.
3. **Standard .NET Metrics (`Meter("ParquetSharpRust")`):**
   - Attach a `MeterListener` or OpenTelemetry meter to `"ParquetSharpRust"` to observe `parquetsharprust.writer.rows`, `parquetsharprust.writer.bytes.compressed`, `parquetsharprust.writer.bytes.uncompressed`, `parquetsharprust.writer.row_group.flush.duration`, `parquetsharprust.reader.rows`, and `parquetsharprust.ffi.calls` (zero overhead when no listener is attached).
4. **Native & Managed Heap Tracking (`MemoryPool`):**
   - `MemoryPool.NativeBytesAllocated`, `MemoryPool.NativeMaxMemory`, and `MemoryPool.ResetNativePeakMemory()` report live and peak allocations on the Rust native heap.
   - `MemoryPool.GetDefaultMemoryPool().BytesAllocated` and `MaxMemory` report managed rental buffer usage.

---

## 3. Critical Correctness & Lifecycle Rules

1. **Always Call `Close()` Before Disposing or Reading Output Streams:**
   - `ParquetFileWriter.Close()`, `Arrow.FileWriter.Close()`, `ParquetRowWriter<T>.Close()`, and `RowGroupWriter.Close()` deterministically flush pending column buffers, write the Parquet footer, and throw on any native or I/O failure.
   - `Dispose()` is idempotent and safe for cleanup in `using` blocks, but swallowing finalization errors during `Dispose()` can mask truncated output if `Close()` was omitted.
   - When writing to a `MemoryStream` or caller-owned `Stream` that you read afterward, pass `leaveOpen: true` to the writer constructor and call `writer.Close()` before resetting `stream.Position = 0`.
2. **Respect Sequential vs. Buffered Row-Group Column Ordering:**
   - `writer.AppendRowGroup()` creates a sequential `RowGroupWriter` (`Buffered == false`). You **must** request columns strictly in schema order (`0 .. NumColumns - 1`) via `NextColumn()` (or `Column(i)` for the immediate next column) and finish writing column `i` before advancing to `i + 1`.
   - `writer.AppendBufferedRowGroup()` creates a buffered `RowGroupWriter` (`Buffered == true`). Use `rowGroup.Column(i)` to write columns in any order or across interleaved row batches (`NextColumn()` throws `ParquetException` on buffered row groups).
   - Every column in a row group must receive the exact same number of rows before closing the row group.
3. **Disposal Ordering & Reader Handle Lifetimes:**
   - Dispose `LogicalColumnWriter<T>` / `ColumnWriter` before closing its parent `RowGroupWriter` or `ParquetFileWriter`.
   - Active `RowGroupReader`, `ColumnReader`, `LogicalColumnReader<T>`, and `Arrow.FileReader.GetRecordBatchReader(...)` streams require their parent `ParquetFileReader` / `Arrow.FileReader` to remain open and undisposed while reading data pages.
   - Finalized metadata objects (`SchemaDescriptor`, `FileMetaData`, `RowGroupMetaData`, `ColumnChunkMetaData`) snapshot their metadata and remain readable after writer/reader disposal.
4. **Format & Feature Boundaries (`NotSupportedException` / `NotImplementedException`):**
   - **Data Page Version:** Only `ParquetDataPageVersion.V2` is supported on write (`WriterPropertiesBuilder.DataPageVersion(ParquetDataPageVersion.V1)` throws `NotSupportedException`). Both V1 and V2 pages are supported on read.
   - **Compression Codecs:** `Uncompressed`, `Snappy`, `Gzip`, `Brotli`, `Zstd`, and `Lz4` / `Lz4Frame` (`LZ4_RAW`) are supported. Legacy `Bz2`, `Lzo`, and `Lz4Hadoop` throw `NotSupportedException`.
   - **Fallback Encodings:** `Plain`, `Rle`, `RleDictionary`, `DeltaBinaryPacked`, `DeltaLengthByteArray`, `DeltaByteArray`, `ByteStreamSplit`, `Alp`, and `AlpRd` are supported (`Encoding.BitPacked` is rejected on write).
   - **Modular Encryption:** `ParquetCipher.AesGcmV1` with 16-byte (128-bit) or 32-byte (256-bit) keys is supported. `ParquetCipher.AesGcmCtrV1` and 24-byte (192-bit) keys throw `NotSupportedException`. Encrypted files require a uniform page-index policy across all columns (do not mix per-column `EnableWritePageIndex`/`DisableWritePageIndex` on encrypted writers).
   - **Unimplemented ParquetSharp Placeholders:** `WriterPropertiesBuilder.MemoryPool(...)`, `FileEncryptionProperties.FileAad`, `FileDecryptionPropertiesBuilder.AadPrefixVerifier(...)`, `PlaintextFilesAllowed()`, and `CryptoFactory.RotateMasterKeys(...)` throw `NotImplementedException`. `MemoryPool.JemallocMemoryPool()` and `MimallocMemoryPool()` throw `NotSupportedException`.
5. **Thread Safety:**
   - Writer and reader instances (`ParquetFileWriter`, `RowGroupWriter`, `ColumnWriter`, `ParquetFileReader`, `RowGroupReader`, `ColumnReader`, `Arrow.FileWriter`, `Arrow.FileReader`) are **not** thread-safe for concurrent calls on the same instance (concurrent entry throws `InvalidOperationException`). Create separate reader/writer instances per thread when parallelizing across files or row groups.
