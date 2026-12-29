# RowGroupWriter

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Public members only; shared calls are shown without ParquetSharpRust-only optional parameters. Optional defaults and nullable-reference annotations are omitted.
Ticks compare API availability, not binary compatibility, behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `RowGroupWriter` | Type declaration (class) | ✓ | ✓ |
| `RowGroupWriter` | `void Close()` | ✓ | ✓ |
| `RowGroupWriter` | `ParquetSharp.ColumnWriter Column(int i)` | ✓ | ✓ |
| `RowGroupWriter` | `void Dispose()` | ✓ | ✓ |
| `RowGroupWriter` | `ParquetSharp.ColumnWriter NextColumn()` | ✓ | ✓ |
| `RowGroupWriter` | `void WriteVariant(ParquetSharp.VariantValue[] values)` | ✗ | ✓ |
| `RowGroupWriter` | `void WriteVariant(ParquetSharp.VariantValue?[] values)` | ✗ | ✓ |
| `RowGroupWriter` | `void WriteVariant(ReadOnlySpan<ParquetSharp.VariantValue> values)` | ✗ | ✓ |
| `RowGroupWriter` | `void WriteVariant(ReadOnlySpan<ParquetSharp.VariantValue?> values)` | ✗ | ✓ |
| `RowGroupWriter` | `property bool Buffered { get; }` | ✓ | ✓ |
| `RowGroupWriter` | `property int CurrentColumn { get; }` | ✓ | ✓ |
| `RowGroupWriter` | `property long EstimatedInProgressBytes { get; }` | ✗ | ✓ |
| `RowGroupWriter` | `property long EstimatedMemoryBytes { get; }` | ✗ | ✓ |
| `RowGroupWriter` | `property long InProgressRows { get; }` | ✗ | ✓ |
| `RowGroupWriter` | `property int NumColumns { get; }` | ✓ | ✓ |
| `RowGroupWriter` | `property long NumRows { get; }` | ✓ | ✓ |
| `RowGroupWriter` | `property ParquetSharp.ParquetFileWriter ParquetFileWriter { get; }` | ✗ | ✓ |
| `RowGroupWriter` | `property long TotalBytesWritten { get; }` | ✓ | ✓ |
| `RowGroupWriter` | `property long TotalCompressedBytes { get; }` | ✓ | ✓ |

`TotalBytesWritten` and `TotalCompressedBytes` report the cumulative uncompressed and compressed bytes written across the row group's columns.

In ParquetSharpRust, `Close` accepts an optional `CancellationToken`.

`ParquetFileWriter.AppendBufferedRowGroup()` sets `Buffered` to `true` and allows `Column(int i)` to open and write columns in any order (`0 .. NumColumns - 1`), including interleaved batch writes across columns; `NextColumn()` is rejected on buffered row groups. On sequential row groups (`AppendRowGroup()`), `NextColumn()` (or `Column(int i)` in strict schema order) advances through columns one at a time.
