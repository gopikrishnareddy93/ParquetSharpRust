# ParquetInspector

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ParquetInspector` | Type declaration (static class) | ✗ | ✓ |
| `ParquetInspector` | `const string CurrentSchemaVersion = "1.0"` | ✗ | ✓ |
| `ParquetInspector` | `const long MaxRecommendedRowGroupUncompressedBytes = 536870912` | ✗ | ✓ |
| `ParquetInspector` | `const long MinRecommendedRowGroupUncompressedBytes = 16777216` | ✗ | ✓ |
| `ParquetInspector` | `static ParquetSharp.ParquetFileInspectionReport Inspect(ParquetSharp.FileMetaData metaData, ParquetSharp.ParquetInspectionOptions? options)` | ✗ | ✓ |
| `ParquetInspector` | `static ParquetSharp.ParquetFileInspectionReport Inspect(ParquetSharp.FileMetaData metaData, ParquetSharp.ParquetInspectionOptions? options, CancellationToken cancellationToken)` | ✗ | ✓ |
| `ParquetInspector` | `static ParquetSharp.ParquetFileInspectionReport Inspect(ParquetSharp.ParquetFileReader reader, ParquetSharp.ParquetInspectionOptions? options)` | ✗ | ✓ |
| `ParquetInspector` | `static ParquetSharp.ParquetFileInspectionReport Inspect(ParquetSharp.ParquetFileReader reader, ParquetSharp.ParquetInspectionOptions? options, CancellationToken cancellationToken)` | ✗ | ✓ |
| `ParquetInspector` | `static ParquetSharp.ParquetFileInspectionReport Inspect(Stream stream, ParquetSharp.ParquetInspectionOptions? options, bool leaveOpen)` | ✗ | ✓ |
| `ParquetInspector` | `static ParquetSharp.ParquetFileInspectionReport Inspect(Stream stream, ParquetSharp.ParquetInspectionOptions? options, bool leaveOpen, CancellationToken cancellationToken)` | ✗ | ✓ |
| `ParquetInspector` | `static ParquetSharp.ParquetFileInspectionReport Inspect(Stream stream, ParquetSharp.ReaderProperties readerProperties, ParquetSharp.ParquetInspectionOptions? options, bool leaveOpen)` | ✗ | ✓ |
| `ParquetInspector` | `static ParquetSharp.ParquetFileInspectionReport Inspect(Stream stream, ParquetSharp.ReaderProperties readerProperties, ParquetSharp.ParquetInspectionOptions? options, bool leaveOpen, CancellationToken cancellationToken)` | ✗ | ✓ |
| `ParquetInspector` | `static ParquetSharp.ParquetFileInspectionReport Inspect(string filePath, ParquetSharp.ParquetInspectionOptions? options)` | ✗ | ✓ |
| `ParquetInspector` | `static ParquetSharp.ParquetFileInspectionReport Inspect(string filePath, ParquetSharp.ParquetInspectionOptions? options, CancellationToken cancellationToken)` | ✗ | ✓ |
| `ParquetInspector` | `static ParquetSharp.ParquetFileInspectionReport Inspect(string filePath, ParquetSharp.ReaderProperties readerProperties, ParquetSharp.ParquetInspectionOptions? options)` | ✗ | ✓ |
| `ParquetInspector` | `static ParquetSharp.ParquetFileInspectionReport Inspect(string filePath, ParquetSharp.ReaderProperties readerProperties, ParquetSharp.ParquetInspectionOptions? options, CancellationToken cancellationToken)` | ✗ | ✓ |

Produces a structured, privacy-safe [`ParquetFileInspectionReport`](ParquetFileInspectionReport.md) summarizing file metadata, row-group distribution, and per-column encodings, compression ratios, dictionary fallback ratios, statistics, Page Index, and Bloom filter sizes without reading data pages.

Cancellation is checked during native metadata reads and between row groups and column chunks when building the report. A canceled inspection does not return a partial report.
