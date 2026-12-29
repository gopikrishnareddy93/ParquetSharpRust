# ParquetFileWriter

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Public members only; shared calls are shown without ParquetSharpRust-only optional parameters. Optional defaults and nullable-reference annotations are omitted.
Ticks compare API availability, not binary compatibility, behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ParquetFileWriter` | Type declaration (class) | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ParquetSharp.Column[] columns, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ParquetSharp.Column[] columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ParquetSharp.Column[] columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ParquetSharp.Column[] columns, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ReadOnlySpan<ParquetSharp.Column> columns, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✗ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ReadOnlySpan<ParquetSharp.Column> columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✗ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ReadOnlySpan<ParquetSharp.Column> columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✗ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ReadOnlySpan<ParquetSharp.Column> columns, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✗ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ParquetSharp.Schema.GroupNode schema, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(Stream stream, ParquetSharp.Column[] columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata, bool leaveOpen)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(Stream stream, ParquetSharp.Column[] columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata, bool leaveOpen)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(Stream stream, ReadOnlySpan<ParquetSharp.Column> columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata, bool leaveOpen)` | ✗ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(Stream stream, ReadOnlySpan<ParquetSharp.Column> columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata, bool leaveOpen)` | ✗ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(Stream stream, ParquetSharp.Schema.GroupNode schema, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata, bool leaveOpen)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ParquetSharp.Column[] columns, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ParquetSharp.Column[] columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ParquetSharp.Column[] columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ParquetSharp.Column[] columns, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ReadOnlySpan<ParquetSharp.Column> columns, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✗ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ReadOnlySpan<ParquetSharp.Column> columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✗ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ReadOnlySpan<ParquetSharp.Column> columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✗ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ReadOnlySpan<ParquetSharp.Column> columns, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✗ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ParquetSharp.Schema.GroupNode schema, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetSharp.RowGroupWriter AppendBufferedRowGroup()` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetSharp.RowGroupWriter AppendRowGroup()` | ✓ | ✓ |
| `ParquetFileWriter` | `void Close()` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetSharp.ColumnDescriptor ColumnDescriptor(int i)` | ✓ | ✓ |
| `ParquetFileWriter` | `void Dispose()` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetSharp.WriterMetricsSnapshot GetMetricsSnapshot()` | ✗ | ✓ |
| `ParquetFileWriter` | `property long EstimatedInProgressBytes { get; }` | ✗ | ✓ |
| `ParquetFileWriter` | `property long EstimatedMemoryBytes { get; }` | ✗ | ✓ |
| `ParquetFileWriter` | `property ParquetSharp.FileMetaData FileMetaData { get; }` | ✓ | ✓ |
| `ParquetFileWriter` | `property long InProgressRows { get; }` | ✗ | ✓ |
| `ParquetFileWriter` | `property IReadOnlyDictionary<string, string> KeyValueMetadata { get; }` | ✓ | ✓ |
| `ParquetFileWriter` | `property ParquetSharp.LogicalTypeFactory LogicalTypeFactory { get; set; }` | ✓ | ✓ |
| `ParquetFileWriter` | `property ParquetSharp.LogicalWriteConverterFactory LogicalWriteConverterFactory { get; set; }` | ✓ | ✓ |
| `ParquetFileWriter` | `property ParquetSharp.SchemaDescriptor Schema { get; }` | ✓ | ✓ |
| `ParquetFileWriter` | `property ParquetSharp.WriterProperties WriterProperties { get; }` | ✓ | ✓ |

`GroupNode` constructors support required and optional groups, `LIST` and `MAP` logical containers, 12-byte `INTERVAL` leaves, `INT96` physical leaves, and unshredded or shredded `VARIANT` groups in addition to required and optional primitive leaves. Sequential row groups (`AppendRowGroup()`) write columns in depth-first leaf order via `NextColumn()`; buffered row groups (`AppendBufferedRowGroup()`) set `RowGroupWriter.Buffered = true` and allow opening and writing columns in any order via `RowGroupWriter.Column(int i)`. See [Major differences from ParquetSharp](../../README.md#major-differences-from-parquetsharp).

`FileMetaData` is null until `Close()` successfully finalizes the file and flushes the managed output. Each subsequent access returns an independent snapshot of the metadata returned by the native writer, including its actual schema, row groups, creator and key/value metadata. This works for paths, write-only nonseekable streams, and encrypted output without reopening or rereading the output. As with the reference writer-created metadata, `Size` is zero (it is not a deserialized footer). Unlike the reference's writer-owned metadata handle, obtained snapshots safely survive writer disposal; querying a disposed or faulted writer throws. Failed finalization never publishes a snapshot.

In ParquetSharpRust, `Close` accepts an optional `CancellationToken`. Native writes observe cancellation between page flushes and column chunks, not during compression of a single page. A token canceled before the call leaves the writer open. If cancellation interrupts a write or finalization, discard the writer and any partial output.
