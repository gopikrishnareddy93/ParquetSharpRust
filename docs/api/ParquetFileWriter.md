# ParquetFileWriter

[Scope and compatibility](../compatibility-contract.md)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ParquetFileWriter` | Type declaration (class) | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ParquetSharp.Column[] columns, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ParquetSharp.Column[] columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ParquetSharp.Column[] columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ParquetSharp.Column[] columns, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(ParquetSharp.IO.OutputStream outputStream, ParquetSharp.Schema.GroupNode schema, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(Stream stream, ParquetSharp.Column[] columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata, bool leaveOpen)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(Stream stream, ParquetSharp.Column[] columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata, bool leaveOpen)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(Stream stream, ParquetSharp.Schema.GroupNode schema, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata, bool leaveOpen)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ParquetSharp.Column[] columns, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ParquetSharp.Column[] columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.Compression compression, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ParquetSharp.Column[] columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ParquetSharp.Column[] columns, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetFileWriter(string path, ParquetSharp.Schema.GroupNode schema, ParquetSharp.WriterProperties writerProperties, IReadOnlyDictionary<string, string> keyValueMetadata)` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetSharp.RowGroupWriter AppendBufferedRowGroup()` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetSharp.RowGroupWriter AppendRowGroup()` | ✓ | ✓ |
| `ParquetFileWriter` | `void Close()` | ✓ | ✓ |
| `ParquetFileWriter` | `ParquetSharp.ColumnDescriptor ColumnDescriptor(int i)` | ✓ | ✓ |
| `ParquetFileWriter` | `void Dispose()` | ✓ | ✓ |
| `ParquetFileWriter` | `property ParquetSharp.FileMetaData FileMetaData { get; }` | ✓ | ✓ |
| `ParquetFileWriter` | `property IReadOnlyDictionary<string, string> KeyValueMetadata { get; }` | ✓ | ✓ |
| `ParquetFileWriter` | `property ParquetSharp.LogicalTypeFactory LogicalTypeFactory { get; set; }` | ✓ | ✓ |
| `ParquetFileWriter` | `property ParquetSharp.LogicalWriteConverterFactory LogicalWriteConverterFactory { get; set; }` | ✓ | ✓ |
| `ParquetFileWriter` | `property ParquetSharp.SchemaDescriptor Schema { get; }` | ✓ | ✓ |
| `ParquetFileWriter` | `property ParquetSharp.WriterProperties WriterProperties { get; }` | ✓ | ✓ |

Schema-node constructors support required, unannotated groups and required/optional primitive leaves. Columns are written in depth-first leaf order using the existing scalar batch APIs. Optional groups, repeated leaves/groups, LIST/MAP shapes, INT96 and unsupported primitive annotations fail explicitly before output is opened. See the [nested schema contract](../compatibility-contract.md#nested-schema-support).

`FileMetaData` is null until `Close()` successfully finalizes the file and flushes the managed output. Each subsequent access returns an independent snapshot of the metadata returned by the native writer, including its actual schema, row groups, creator and key/value metadata. This works for paths, write-only nonseekable streams, and encrypted output without reopening or rereading the output. As with the reference writer-created metadata, `Size` is zero (it is not a deserialized footer). Unlike the reference's writer-owned metadata handle, obtained snapshots safely survive writer disposal; querying a disposed or faulted writer throws. Failed finalization never publishes a snapshot.
