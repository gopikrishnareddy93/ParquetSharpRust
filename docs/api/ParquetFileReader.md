# ParquetFileReader

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ParquetFileReader` | Type declaration (class) | ✓ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(ParquetSharp.IO.RandomAccessFile randomAccessFile)` | ✓ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(ParquetSharp.IO.RandomAccessFile randomAccessFile, CancellationToken cancellationToken)` | ✗ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(ParquetSharp.IO.RandomAccessFile randomAccessFile, ParquetSharp.ReaderProperties readerProperties)` | ✓ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(ParquetSharp.IO.RandomAccessFile randomAccessFile, ParquetSharp.ReaderProperties readerProperties, CancellationToken cancellationToken)` | ✗ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(Stream stream, ParquetSharp.ReaderProperties readerProperties, bool leaveOpen)` | ✓ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(Stream stream, ParquetSharp.ReaderProperties readerProperties, bool leaveOpen, CancellationToken cancellationToken)` | ✗ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(Stream stream, bool leaveOpen)` | ✓ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(Stream stream, bool leaveOpen, CancellationToken cancellationToken)` | ✗ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(string path)` | ✓ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(string path, CancellationToken cancellationToken)` | ✗ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(string path, ParquetSharp.ReaderProperties readerProperties)` | ✓ | ✓ |
| `ParquetFileReader` | `ParquetFileReader(string path, ParquetSharp.ReaderProperties readerProperties, CancellationToken cancellationToken)` | ✗ | ✓ |
| `ParquetFileReader` | `void Close()` | ✓ | ✓ |
| `ParquetFileReader` | `void Dispose()` | ✓ | ✓ |
| `ParquetFileReader` | `ParquetSharp.ColumnIndex? GetColumnIndex(int rowGroupIndex, int columnIndex)` | ✗ | ✓ |
| `ParquetFileReader` | `ParquetSharp.ReaderMetricsSnapshot GetMetricsSnapshot()` | ✗ | ✓ |
| `ParquetFileReader` | `ParquetSharp.OffsetIndex? GetOffsetIndex(int rowGroupIndex, int columnIndex)` | ✗ | ✓ |
| `ParquetFileReader` | `ParquetSharp.RowGroupReader RowGroup(int i)` | ✓ | ✓ |
| `ParquetFileReader` | `property ParquetSharp.FileMetaData FileMetaData { get; }` | ✓ | ✓ |
| `ParquetFileReader` | `property ParquetSharp.LogicalReadConverterFactory LogicalReadConverterFactory { get; set; }` | ✓ | ✓ |
| `ParquetFileReader` | `property ParquetSharp.LogicalTypeFactory LogicalTypeFactory { get; set; }` | ✓ | ✓ |

Constructor tokens cancel metadata loading. To cancel a data scan, use [`RowGroupReader.Column(int, CancellationToken)`](RowGroupReader.md).
