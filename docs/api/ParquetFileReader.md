# ParquetFileReader

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Public members only; shared calls are shown without ParquetSharpRust-only optional parameters. Optional defaults and nullable-reference annotations are omitted.
Ticks compare API availability, not binary compatibility, behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ParquetFileReader` | Type declaration (class) | ✓ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(ParquetSharp.IO.RandomAccessFile randomAccessFile)` | ✓ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(ParquetSharp.IO.RandomAccessFile randomAccessFile, ParquetSharp.ReaderProperties readerProperties)` | ✓ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(Stream stream, ParquetSharp.ReaderProperties readerProperties, bool leaveOpen)` | ✓ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(Stream stream, bool leaveOpen)` | ✓ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(string path)` | ✓ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(string path, ParquetSharp.ReaderProperties readerProperties)` | ✓ | ✓ |
| `ParquetFileReader` | `void Close()` | ✓ | ✓ |
| `ParquetFileReader` | `void Dispose()` | ✓ | ✓ |
| `ParquetFileReader` | `ParquetSharp.ColumnIndex? GetColumnIndex(int rowGroupIndex, int columnIndex)` | ✗ | ✓ |
| `ParquetFileReader` | `ParquetSharp.ReaderMetricsSnapshot GetMetricsSnapshot()` | ✗ | ✓ |
| `ParquetFileReader` | `ParquetSharp.OffsetIndex? GetOffsetIndex(int rowGroupIndex, int columnIndex)` | ✗ | ✓ |
| `ParquetFileReader` | `ParquetSharp.RowGroupReader RowGroup(int i)` | ✓ | ✓ |
| `ParquetFileReader` | `property ParquetSharp.FileMetaData FileMetaData { get; }` | ✓ | ✓ |
| `ParquetFileReader` | `property ParquetSharp.LogicalReadConverterFactory LogicalReadConverterFactory { get; set; }` | ✓ | ✓ |
| `ParquetFileReader` | `property ParquetSharp.LogicalTypeFactory LogicalTypeFactory { get; set; }` | ✓ | ✓ |

In ParquetSharpRust, the constructors accept an optional `CancellationToken` to cancel metadata loading. To cancel a data scan, pass the token to [`RowGroupReader.Column`](RowGroupReader.md).
