# Diagnostics, Automated Tuning & Live Telemetry Guide

`ParquetSharpRust` includes built-in diagnostics, a deterministic performance tuning advisor, and live writer/reader telemetry designed for both developers and AI coding agents. Together, these APIs enable a **closed-loop tuning workflow**:

1. **Inspect** existing Parquet files or streams (`ParquetInspector.Inspect(...)` / `FileMetaData.Inspect(...)`) to get a compact, privacy-safe summary of row-group distributions, column encodings, compression ratios, dictionary fallback rates, statistics, Page Indexes, and Bloom filters.
2. **Analyze & Tune** (`ParquetTuningAdvisor.Analyze(...)` / `ParquetTuningAdvisor.AnalyzeSample(...)`) against a workload goal (`TuningGoal`) using deterministic rules (`PSR_TUNE_001`–`PSR_TUNE_007`), then apply recommendations directly to `WriterPropertiesBuilder` and `ReaderProperties` or generate copy-pasteable C# builder code.
3. **Monitor Live Writer Sizing & Telemetry** (`InProgressRows`, `EstimatedInProgressBytes`, `EstimatedMemoryBytes`, `GetMetricsSnapshot()`, `ParquetSharpRustTelemetry`, and `MemoryPool`) to flush row groups by target byte size and observe FFI/native heap metrics in real time.

---

## 1. File & Layout Inspection (`ParquetInspector`)

[`ParquetInspector`](api/ParquetInspector.md) inspects a file path, `Stream`, `ParquetFileReader`, or [`FileMetaData`](api/FileMetaData.md) and returns a [`ParquetFileInspectionReport`](api/ParquetFileInspectionReport.md).

By default (`ParquetInspectionOptions.Default`), inspection is **privacy-safe and token-efficient**:
- Column min/max statistics values are redacted (`IncludeColumnStatisticsValues = false`, `StatisticsValuesRedacted = true`) so sensitive data values never leak into logs or LLM context windows.
- File and column key-value metadata values are redacted (`IncludeKeyValueMetadata = false`, `KeyValueMetadataRedacted = true`) while still reporting key counts.
- Page Index (`ColumnIndex` / `OffsetIndex`) byte sizes and page counts are summarized (`IncludePageIndexSummary = true`) when an open `ParquetFileReader`, path, or `Stream` is supplied.

### Inspecting a Parquet File and Checking Layout Health

```csharp
using System;
using ParquetSharpRust;

// Inspect with privacy-safe defaults (min/max values and KV metadata redacted)
ParquetFileInspectionReport report = ParquetInspector.Inspect("events.parquet");

Console.WriteLine($"Rows: {report.NumRows:N0}, Row groups: {report.NumRowGroups}, Columns: {report.NumColumns}");
Console.WriteLine($"Uncompressed: {report.TotalUncompressedBytes:N0} B -> Compressed: {report.TotalCompressedBytes:N0} B ({report.OverallCompressionRatio:F2}x)");

// Check row-group sizing and skew flags (recommended target: 16 MiB - 512 MiB uncompressed)
RowGroupDistributionSummary dist = report.RowGroupDistribution;
if (dist.AreRowGroupsConsistentlyUndersized || dist.TooSmallRowGroupCount > 0)
{
    Console.WriteLine($"Warning: {dist.TooSmallRowGroupCount} undersized row group(s); median uncompressed size is {dist.MedianUncompressedBytes:N0} B.");
}
if (dist.TooLargeRowGroupCount > 0)
{
    Console.WriteLine($"Warning: {dist.TooLargeRowGroupCount} oversized row group(s); max uncompressed size is {dist.MaxUncompressedBytes:N0} B.");
}
if (dist.HasTrailingTinyRowGroup)
{
    Console.WriteLine("Note: Trailing row group is much smaller than the file median.");
}

// Inspect per-column encodings, compression share, dictionary fallback, and indexing
foreach (ColumnInspectionSummary col in report.Columns)
{
    Console.WriteLine(
        $"[{col.ColumnIndex}] {col.ColumnPath} ({col.PhysicalType} / {col.LogicalType}): " +
        $"{col.Compression}, {col.TotalCompressedBytes:N0} B ({col.FileSizeSharePercent:F1}% of file), " +
        $"ratio {col.CompressionRatio:F2}x, dict fallback {col.DictionaryFallbackRatio:P0}");

    if (col.HasDictionaryFallback && col.DictionaryFallbackRatio >= 0.50)
    {
        Console.WriteLine($"  -> High dictionary fallback ({col.FallbackPlainDataPageCount} plain fallback pages vs {col.DictionaryDataPageCount} dict pages)");
    }

    if (col.PageIndexSummary is { } pageIndex)
    {
        Console.WriteLine(
            $"  -> PageIndex: {pageIndex.IndexedPageCount} pages, " +
            $"BoundaryOrder={pageIndex.BoundaryOrder}, {pageIndex.TotalPageIndexBytes:N0} B");
    }
}

// Export deterministic camelCase JSON for logs or AI agent workflows
string json = report.ToJson(indented: true);
```

### Opting In to Statistics Values or Inspecting via `FileMetaData`

When debugging data ranges in a trusted environment, enable `IncludeColumnStatisticsValues` and `IncludeKeyValueMetadata`:

```csharp
using System;
using ParquetSharpRust;

using var reader = new ParquetFileReader("events.parquet");

var options = new ParquetInspectionOptions
{
    IncludeColumnStatisticsValues = true,
    IncludeKeyValueMetadata = true,
    IncludePageIndexSummary = true
};

// Inspect via ParquetInspector(reader, options) for full PageIndex probing,
// or via reader.FileMetaData.Inspect(options) for a footer-only inspection:
ParquetFileInspectionReport detailedReport = ParquetInspector.Inspect(reader, options);

foreach (ColumnInspectionSummary col in detailedReport.Columns)
{
    if (col.Statistics is { HasMinMax: true } stats)
    {
        Console.WriteLine($"{col.ColumnPath}: min={stats.MinValue}, max={stats.MaxValue}, nulls={stats.NullCount}");
    }
}
```

---

## 2. Automated Workload Tuning (`ParquetTuningAdvisor`)

[`ParquetTuningAdvisor`](api/ParquetTuningAdvisor.md) evaluates a [`ParquetFileInspectionReport`](api/ParquetFileInspectionReport.md) (or a file path, `Stream`, `ParquetFileReader`, `FileMetaData`, or in-memory `Apache.Arrow.RecordBatch` sample) against a target [`TuningGoal`](api/TuningGoal.md) and returns a [`ParquetTuningReport`](api/ParquetTuningReport.md).

### Supported `TuningGoal` Presets

| `TuningGoal` | Optimization Priority |
| :--- | :--- |
| `TuningGoal.Balanced` | Balanced write speed, compression ratio, and scan efficiency (`Zstd(1)`, targeted encodings). |
| `TuningGoal.MaxWriteThroughput` | Maximum ingestion speed (`Snappy` or `Lz4Frame`, disables unproductive dictionaries). |
| `TuningGoal.MinFileSize` | Smallest storage footprint (`Zstd(6)`, `Alp`, `ByteStreamSplit`, `DeltaBinaryPacked`, integer decimals). |
| `TuningGoal.FastSelectiveReads` | Fast predicate pushdown and point lookups (Page Index `ColumnIndex`/`OffsetIndex`, Split-Block Bloom filters, `ReadBufferSize`). |
| `TuningGoal.LowMemory` | Bounded writer/reader memory footprint (~16 MiB target row groups, 1 MiB dict/page caps, disabled high-fallback dictionaries). |

### Built-In Tuning Rules (`PSR_TUNE_001`–`PSR_TUNE_007`)

| Rule Code | Constant | What It Detects & Recommends |
| :--- | :--- | :--- |
| `PSR_TUNE_001` | `RuleUnproductiveDictionary` | Columns where dictionary encoding falls back to plain pages (`DictionaryFallbackRatio >= 0.25` / `0.50`) or high-cardinality sample columns (>20% unique). Recommends `.DisableDictionary(column)`. |
| `PSR_TUNE_002` | `RuleFloatingPointEncoding` | `FLOAT` / `DOUBLE` columns without specialized floating-point encoding. Recommends `Encoding.Alp` (or `Encoding.ByteStreamSplit` for `LowMemory`) + `.DisableDictionary(column)`. |
| `PSR_TUNE_003` | `RuleMonotonicOrTemporalDeltaEncoding` | `INT32` / `INT64` timestamp, date, time, or sorted/monotonic integer columns (`BoundaryOrder.Ascending` / `Descending`) using `Plain` or dictionary encoding. Recommends `Encoding.DeltaBinaryPacked` + `.DisableDictionary(column)`. |
| `PSR_TUNE_004` | `RuleDecimalStorageWidth` | `DECIMAL(p, s)` columns with precision `p <= 18` stored as `BYTE_ARRAY` or `FIXED_LEN_BYTE_ARRAY` instead of `INT32` (`p <= 9`) or `INT64` (`p <= 18`). Recommends `.EnableStoreDecimalAsInteger()`. |
| `PSR_TUNE_005` | `RuleRowGroupSizing` | Undersized (<16 MiB uncompressed), oversized (>512 MiB uncompressed), or memory-heavy row groups. Computes and recommends `.MaxRowGroupLength(targetRows)` and page/dictionary size caps for `LowMemory`. |
| `PSR_TUNE_006` | `RulePointLookupIndexAndBloomFilter` | Missing Page Index or Split-Block Bloom filters under `FastSelectiveReads` (or unnecessary Bloom filters under `MaxWriteThroughput` / `LowMemory`). Recommends `.EnableWritePageIndex()`, `.EnableBloomFilter(column)`, and `ReaderProperties.BufferSize`. |
| `PSR_TUNE_007` | `RuleCodecSelection` | Suboptimal compression codec for the chosen `TuningGoal` on columns >= 4 KiB. Recommends `Compression.Snappy` (`MaxWriteThroughput`), `Compression.Zstd` + level `6` (`MinFileSize`), or `Compression.Zstd` + level `1` (`Balanced`). |

### Analyzing an Existing File and Applying Recommendations

```csharp
using System;
using ParquetSharpRust;

// 1. Analyze an existing Parquet file for a specific workload goal
ParquetTuningReport tuningReport = ParquetTuningAdvisor.Analyze(
    "events.parquet",
    TuningGoal.MaxWriteThroughput);

foreach (TuningRecommendation rec in tuningReport.Recommendations)
{
    Console.WriteLine($"[{rec.Code}] ({rec.Severity} severity, {rec.Impact} impact) {rec.Title}");
    Console.WriteLine($"  Target: {rec.TargetColumn ?? "<file-wide>"}");
    Console.WriteLine($"  Rationale: {rec.Rationale}");
}

// 2. Apply recommendations directly to WriterPropertiesBuilder and ReaderProperties
var writerBuilder = new WriterPropertiesBuilder();
tuningReport.ApplyTo(writerBuilder);
using WriterProperties optimizedWriterProps = writerBuilder.Build();

using var optimizedReaderProps = ReaderProperties.GetDefaultReaderProperties();
tuningReport.ApplyTo(optimizedReaderProps);

// 3. Or emit copy-pasteable C# builder configuration code
Console.WriteLine("\nSuggested C# WriterPropertiesBuilder calls:");
Console.WriteLine(tuningReport.ToCSharpBuilderCode("writerBuilder"));
```

### Pre-Write Tuning from an `Apache.Arrow.RecordBatch` Sample

When designing a new writer pipeline before any Parquet file exists on disk, pass a representative `Apache.Arrow.RecordBatch` to `ParquetTuningAdvisor.AnalyzeSample(...)`:

```csharp
using System;
using Apache.Arrow;
using Apache.Arrow.Types;
using ParquetSharpRust;
using ParquetSharpRust.Arrow;

var schema = new Apache.Arrow.Schema.Builder()
    .Field(new Field("event_time", TimestampType.Default, nullable: false))
    .Field(new Field("trace_id", StringType.Default, nullable: false))
    .Field(new Field("latency_ms", DoubleType.Default, nullable: false))
    .Build();

// Build or obtain a representative sample RecordBatch
using var sampleBatch = new RecordBatch(
    schema,
    new IArrowArray[]
    {
        new TimestampArray.Builder().AppendRange(new[] { 1000L, 1001L, 1002L, 1003L }).Build(),
        new StringArray.Builder().AppendRange(new[] { "req-1", "req-2", "req-3", "req-4" }).Build(),
        new DoubleArray.Builder().AppendRange(new[] { 12.4, 15.8, 11.2, 19.1 }).Build()
    },
    length: 4);

// Analyze the sample batch and apply recommendations before writing
ParquetTuningReport sampleTuning = ParquetTuningAdvisor.AnalyzeSample(sampleBatch, TuningGoal.Balanced);

var builder = new WriterPropertiesBuilder();
sampleTuning.ApplyTo(builder);
using WriterProperties writerProps = builder.Build();

using var fileWriter = new FileWriter("traces.parquet", schema, writerProps);
fileWriter.WriteRecordBatch(sampleBatch);
fileWriter.Close();
```

---

## 3. Live Writer Sizing & Runtime Telemetry

### Byte-Targeted Row Group Flushing (`EstimatedInProgressBytes` & `EstimatedMemoryBytes`)

Parquet's `WriterPropertiesBuilder.MaxRowGroupLength(long)` bounds row groups by **row count**, but wide or variable-length schemas (`STRING`, `BYTE_ARRAY`, `VARIANT`, nested `LIST`/`MAP`) vary dramatically in bytes per row.

`ParquetFileWriter`, `RowGroupWriter`, `Arrow.FileWriter`, and `RowOriented.ParquetRowWriter<TTuple>` expose live active row-group metrics directly from the Rust writer:
- `InProgressRows`: Number of rows written to the active (unflushed) row group.
- `EstimatedInProgressBytes`: Estimated encoded bytes accumulated in the active row group (`in_progress_size` in Rust).
- `EstimatedMemoryBytes`: Estimated live buffer memory held by the active row group's column writers and page staging (` in_progress_memory_usage` in Rust).

```csharp
using System;
using Apache.Arrow;
using ParquetSharpRust.Arrow;

const long TargetRowGroupBytes = 128L * 1024 * 1024; // 128 MiB target per row group
const long MaxActiveMemoryBytes = 256L * 1024 * 1024; // 256 MiB memory ceiling

public static void WriteStreamWithByteBudget(
    FileWriter writer,
    System.Collections.Generic.IEnumerable<RecordBatch> batches)
{
    writer.NewBufferedRowGroup();

    foreach (RecordBatch batch in batches)
    {
        writer.WriteBufferedRecordBatch(batch);

        if (writer.EstimatedInProgressBytes >= TargetRowGroupBytes ||
            writer.EstimatedMemoryBytes >= MaxActiveMemoryBytes)
        {
            // Flush the current buffered row group and start a fresh one
            writer.NewBufferedRowGroup();
        }
    }

    writer.Close();
}
```

### Per-Reader and Per-Writer Session Snapshots (`GetMetricsSnapshot()`)

Every writer (`ParquetFileWriter`, `Arrow.FileWriter`, `RowOriented.ParquetRowWriter<TTuple>`) exposes `GetMetricsSnapshot()` returning a [`WriterMetricsSnapshot`](api/WriterMetricsSnapshot.md), and every reader (`ParquetFileReader`, `Arrow.FileReader`, `RowOriented.ParquetRowReader<TTuple>`) exposes `GetMetricsSnapshot()` returning a [`ReaderMetricsSnapshot`](api/ReaderMetricsSnapshot.md). Snapshots remain inspectable even after `Close()` or `Dispose()`.

```csharp
using System;
using ParquetSharpRust;

using var writer = new ParquetFileWriter("metrics_demo.parquet", new Column[]
{
    new Column<long>("Id"),
    new Column<double>("Score")
});

using (RowGroupWriter rg = writer.AppendRowGroup())
{
    using (var idWriter = rg.NextColumn().LogicalWriter<long>())
    {
        idWriter.WriteBatch(new long[] { 1, 2, 3, 4 });
    }
    using (var scoreWriter = rg.NextColumn().LogicalWriter<double>())
    {
        scoreWriter.WriteBatch(new double[] { 98.5, 87.0, 92.3, 99.1 });
    }

    Console.WriteLine(
        $"Active row group before Close: rows={writer.InProgressRows}, " +
        $"inProgressBytes={writer.EstimatedInProgressBytes}, memoryBytes={writer.EstimatedMemoryBytes}");
}

writer.Close();

WriterMetricsSnapshot writeMetrics = writer.GetMetricsSnapshot();
Console.WriteLine(
    $"Writer summary: rows={writeMetrics.TotalRowsWritten}, rowGroups={writeMetrics.RowGroupsFlushed}, " +
    $"uncompressed={writeMetrics.TotalUncompressedBytes} B, compressed={writeMetrics.TotalCompressedBytes} B, " +
    $"ffiCalls={writeMetrics.FfiWriteCalls}, flushDuration={writeMetrics.TotalFlushDuration.TotalMilliseconds:F2} ms, " +
    $"peakNativeBytes={writeMetrics.PeakEstimatedNativeMemoryBytes} B");

using var reader = new ParquetFileReader("metrics_demo.parquet");
using (RowGroupReader rgReader = reader.RowGroup(0))
{
    _ = rgReader.Column(0).LogicalReader<long>().ReadAll(4);
    _ = rgReader.Column(1).LogicalReader<double>().ReadAll(4);
}
reader.Close();

ReaderMetricsSnapshot readMetrics = reader.GetMetricsSnapshot();
Console.WriteLine(
    $"Reader summary: rows={readMetrics.TotalRowsRead}, rowGroups={readMetrics.RowGroupsRead}, " +
    $"columns={readMetrics.ColumnsRead}, ffiCalls={readMetrics.FfiReadCalls}, " +
    $"readDuration={readMetrics.TotalReadDuration.TotalMilliseconds:F2} ms");
```

### Process-Wide `System.Diagnostics.Metrics` (`ParquetSharpRustTelemetry`) & `MemoryPool`

[`ParquetSharpRustTelemetry`](api/ParquetSharpRustTelemetry.md) publishes standard .NET `System.Diagnostics.Metrics` instruments on `Meter("ParquetSharpRust")` (`ParquetSharpRustTelemetry.MeterName`) with zero overhead when no listener is attached:

| Instrument Name | Type | Unit | Description |
| :--- | :--- | :--- | :--- |
| `parquetsharprust.writer.rows` | `Counter<long>` | `{row}` | Total number of rows written. |
| `parquetsharprust.writer.bytes.compressed` | `Counter<long>` | `By` | Total compressed bytes written across flushed row groups. |
| `parquetsharprust.writer.bytes.uncompressed` | `Counter<long>` | `By` | Total uncompressed bytes written across flushed row groups. |
| `parquetsharprust.writer.row_group.flush.duration` | `Histogram<double>` | `ms` | Duration of row group flushes in milliseconds. |
| `parquetsharprust.reader.rows` | `Counter<long>` | `{row}` | Total number of rows read. |
| `parquetsharprust.ffi.calls` | `Counter<long>` | `{call}` | Total number of FFI calls across the native Rust boundary. |

You can subscribe in-process with `MeterListener`, `dotnet-counters monitor --counters ParquetSharpRust`, or OpenTelemetry (`AddMeter(ParquetSharpRustTelemetry.MeterName)`):

```csharp
using System;
using System.Diagnostics.Metrics;
using ParquetSharpRust;

using var listener = new MeterListener();
listener.InstrumentPublished = (instrument, meterListener) =>
{
    if (instrument.Meter.Name == ParquetSharpRustTelemetry.MeterName)
    {
        meterListener.EnableMeasurementEvents(instrument);
    }
};
listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, state) =>
{
    Console.WriteLine($"{instrument.Name}: +{measurement} {instrument.Unit}");
});
listener.SetMeasurementEventCallback<double>((instrument, measurement, tags, state) =>
{
    Console.WriteLine($"{instrument.Name}: {measurement:F2} {instrument.Unit}");
});
listener.Start();

// Track native Rust allocator high-water mark alongside managed buffers
var pool = MemoryPool.GetDefaultMemoryPool();
pool.ResetNativePeakMemory();
Console.WriteLine($"Live native Rust heap: {pool.NativeBytesAllocated:N0} B (peak: {pool.NativeMaxMemory:N0} B)");
```

---

## 4. Native symbols and mixed-mode traces

Use `ParquetSharpRust-native-symbols-<version>.zip` from the **same release** as the deployed package. Extract the folder for the process RID, including the correct Linux libc. Keep the original deployed library: rebuilding the same sources can produce a different symbol identity. The NuGet `.snupkg` contains only managed portable PDBs.

- **Visual Studio:** Enable native code debugging alongside managed debugging. Add the extracted Windows RID directory under **Tools > Options > Debugging > Symbols**. In **Debug > Windows > Modules**, select `parquet_sharp_rust_ffi.dll`, choose **Load Symbols**, and confirm the matching PDB loaded.
- **dotnet-trace and PerfView:** Capture `dotnet-trace collect --process-id <pid> --output parquet.nettrace` and open the trace in PerfView. Add the extracted Windows directory to the symbol path and use **Lookup Symbols** on the native module. EventPipe samples may stop at the managed/native transition; symbols cannot reconstruct missing frames. For native CPU stacks, collect with PerfView's Windows CPU sampling (ETW) or `perf` on Linux.
- **GDB:** Put `libparquet_sharp_rust_ffi.so.debug` next to the deployed `.so` or in its `.debug` subdirectory. GDB checks the embedded `.gnu_debuglink` checksum. Attach with `gdb -p <pid>` and check `info sharedlibrary` before `thread apply all bt`.
- **LLDB:** Keep the `.dSYM` bundle intact. Attach with `lldb -p <pid>`, then run `target symbols add /path/to/libparquet_sharp_rust_ffi.dylib.dSYM` and `image list -v`. The bundle UUID must match the loaded image.

Release builds retain line tables for the FFI crate, not full local variables. Optimization can inline functions and omit frames.

## See Also

- [Agent Skill (`skills/parquetsharprust/SKILL.md`)](../skills/parquetsharprust/SKILL.md)
- [`ParquetInspector` API Reference](api/ParquetInspector.md)
- [`ParquetTuningAdvisor` API Reference](api/ParquetTuningAdvisor.md)
- [`WriterMetricsSnapshot`](api/WriterMetricsSnapshot.md) · [`ReaderMetricsSnapshot`](api/ReaderMetricsSnapshot.md) · [`ParquetSharpRustTelemetry`](api/ParquetSharpRustTelemetry.md)
- [Benchmark Report](benchmarks.md)
