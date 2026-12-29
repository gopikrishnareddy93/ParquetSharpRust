# Arrow.FileReader

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Behavior and supported values: [Arrow bridge](README.md).

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Arrow.FileReader` | Type declaration (class) | ✓ | ✓ |
| `Arrow.FileReader` | `FileReader(ParquetSharp.IO.RandomAccessFile file, ParquetSharp.ReaderProperties properties, ParquetSharp.Arrow.ArrowReaderProperties arrowProperties)` | ✓ | ✓ |
| `Arrow.FileReader` | `FileReader(Stream stream, ParquetSharp.ReaderProperties properties, ParquetSharp.Arrow.ArrowReaderProperties arrowProperties, bool leaveOpen)` | ✓ | ✓ |
| `Arrow.FileReader` | `FileReader(string path, ParquetSharp.ReaderProperties properties, ParquetSharp.Arrow.ArrowReaderProperties arrowProperties)` | ✓ | ✓ |
| `Arrow.FileReader` | `void Dispose()` | ✓ | ✓ |
| `Arrow.FileReader` | `ParquetSharp.ReaderMetricsSnapshot GetMetricsSnapshot()` | ✗ | ✓ |
| `Arrow.FileReader` | `Apache.Arrow.Ipc.IArrowArrayStream GetRecordBatchReader(int[] rowGroups, int[] columns)` | ✓ | ✓ |
| `Arrow.FileReader` | `Apache.Arrow.Ipc.IArrowArrayStream GetRecordBatchReader(ReadOnlySpan<int> rowGroups, ReadOnlySpan<int> columns)` | ✗ | ✓ |
| `Arrow.FileReader` | `property int NumRowGroups { get; }` | ✓ | ✓ |
| `Arrow.FileReader` | `property ParquetSharp.ParquetFileReader ParquetReader { get; }` | ✓ | ✓ |
| `Arrow.FileReader` | `property Apache.Arrow.Schema Schema { get; }` | ✓ | ✓ |
| `Arrow.FileReader` | `property ParquetSharp.Arrow.SchemaManifest SchemaManifest { get; }` | ✓ | ✓ |

The stream returned by `GetRecordBatchReader` passes the token from the existing `ReadNextRecordBatchAsync` method to native decoding. It does not move native decode or stream I/O off the calling thread. Canceling a batch does not consume it; the next read can retry it.
