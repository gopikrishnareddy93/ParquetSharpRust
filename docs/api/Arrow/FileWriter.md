# Arrow.FileWriter

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Behavior and supported values: [Arrow bridge](README.md).

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Public members only; shared calls are shown without ParquetSharpRust-only optional parameters. Optional defaults and nullable-reference annotations are omitted.
Ticks compare API availability, not binary compatibility, behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Arrow.FileWriter` | Type declaration (class) | ✓ | ✓ |
| `Arrow.FileWriter` | `FileWriter(ParquetSharp.IO.OutputStream outputStream, Apache.Arrow.Schema schema, ParquetSharp.WriterProperties properties, ParquetSharp.Arrow.ArrowWriterProperties arrowProperties)` | ✓ | ✓ |
| `Arrow.FileWriter` | `FileWriter(Stream stream, Apache.Arrow.Schema schema, ParquetSharp.WriterProperties properties, ParquetSharp.Arrow.ArrowWriterProperties arrowProperties, bool leaveOpen)` | ✓ | ✓ |
| `Arrow.FileWriter` | `FileWriter(string path, Apache.Arrow.Schema schema, ParquetSharp.WriterProperties properties, ParquetSharp.Arrow.ArrowWriterProperties arrowProperties)` | ✓ | ✓ |
| `Arrow.FileWriter` | `void Close()` | ✓ | ✓ |
| `Arrow.FileWriter` | `void Dispose()` | ✓ | ✓ |
| `Arrow.FileWriter` | `ParquetSharp.WriterMetricsSnapshot GetMetricsSnapshot()` | ✗ | ✓ |
| `Arrow.FileWriter` | `void NewBufferedRowGroup()` | ✓ | ✓ |
| `Arrow.FileWriter` | `void NewRowGroup()` | ✓ | ✓ |
| `Arrow.FileWriter` | `void NewRowGroup(long chunkSize)` | ✓ | ✓ |
| `Arrow.FileWriter` | `void WriteBufferedRecordBatch(Apache.Arrow.RecordBatch recordBatch)` | ✓ | ✓ |
| `Arrow.FileWriter` | `void WriteColumnChunk(Apache.Arrow.ChunkedArray array)` | ✓ | ✓ |
| `Arrow.FileWriter` | `void WriteColumnChunk(Apache.Arrow.IArrowArray array)` | ✓ | ✓ |
| `Arrow.FileWriter` | `void WriteRecordBatch(Apache.Arrow.RecordBatch recordBatch, long chunkSize)` | ✓ | ✓ |
| `Arrow.FileWriter` | `void WriteTable(Apache.Arrow.Table table, long chunkSize)` | ✓ | ✓ |
| `Arrow.FileWriter` | `property long EstimatedInProgressBytes { get; }` | ✗ | ✓ |
| `Arrow.FileWriter` | `property long EstimatedMemoryBytes { get; }` | ✗ | ✓ |
| `Arrow.FileWriter` | `property long InProgressRows { get; }` | ✗ | ✓ |
| `Arrow.FileWriter` | `property Apache.Arrow.Schema Schema { get; }` | ✓ | ✓ |

In ParquetSharpRust, `Close`, `NewBufferedRowGroup`, `NewRowGroup`, `WriteBufferedRecordBatch`, `WriteColumnChunk`, `WriteRecordBatch`, and `WriteTable` accept an optional `CancellationToken`. Cancellation throws `OperationCanceledException` with the supplied token. If cancellation interrupts a write or row-group flush, discard the writer and any partial output.
