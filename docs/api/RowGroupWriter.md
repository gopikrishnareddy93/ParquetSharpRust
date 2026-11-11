# RowGroupWriter

[Scope and compatibility](../compatibility-contract.md)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `RowGroupWriter` | Type declaration (class) | ✓ | ✓ |
| `RowGroupWriter` | `void Close()` | ✓ | ✓ |
| `RowGroupWriter` | `ParquetSharp.ColumnWriter Column(int i)` | ✓ | ✓ |
| `RowGroupWriter` | `void Dispose()` | ✓ | ✓ |
| `RowGroupWriter` | `ParquetSharp.ColumnWriter NextColumn()` | ✓ | ✓ |
| `RowGroupWriter` | `void WriteVariant(ReadOnlySpan<ParquetSharp.VariantValue> values)` | ✗ | ✓ |
| `RowGroupWriter` | `void WriteVariant(ReadOnlySpan<ParquetSharp.VariantValue?> values)` | ✗ | ✓ |
| `RowGroupWriter` | `property bool Buffered { get; }` | ✓ | ✓ |
| `RowGroupWriter` | `property int CurrentColumn { get; }` | ✓ | ✓ |
| `RowGroupWriter` | `property int NumColumns { get; }` | ✓ | ✓ |
| `RowGroupWriter` | `property long NumRows { get; }` | ✓ | ✓ |
| `RowGroupWriter` | `property ParquetSharp.ParquetFileWriter ParquetFileWriter { get; }` | ✗ | ✓ |
| `RowGroupWriter` | `property long TotalBytesWritten { get; }` | ✓ | ✗ |
| `RowGroupWriter` | `property long TotalCompressedBytes { get; }` | ✓ | ✗ |

The reference counters are not simply final row-group sizes: `TotalBytesWritten` changes from current-column emitted page sizes to all columns after group close; `TotalCompressedBytes` counts buffered dictionary data pages using the C++ page-header object size and becomes zero after group close. The pinned backend does not expose equivalent live metrics, especially for encrypted output.
