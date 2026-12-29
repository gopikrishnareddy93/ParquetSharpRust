# ColumnWriter

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Public members only; shared calls are shown without ParquetSharpRust-only optional parameters. Optional defaults and nullable-reference annotations are omitted.
Ticks compare API availability, not binary compatibility, behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ColumnWriter` | Type declaration (class) | ✓ | ✓ |
| `ColumnWriter` | `TReturn Apply<TReturn>(ParquetSharp.IColumnWriterVisitor<TReturn> visitor)` | ✓ | ✓ |
| `ColumnWriter` | `long Close()` | ✓ | ✓ |
| `ColumnWriter` | `void Dispose()` | ✓ | ✓ |
| `ColumnWriter` | `ParquetSharp.LogicalColumnWriter<TElement> LogicalWriterOverride<TElement>(int bufferLength)` | ✓ | ✓ |
| `ColumnWriter` | `ParquetSharp.LogicalColumnWriter LogicalWriter(int bufferLength)` | ✓ | ✓ |
| `ColumnWriter` | `ParquetSharp.LogicalColumnWriter<TElement> LogicalWriter<TElement>(int bufferLength)` | ✓ | ✓ |
| `ColumnWriter` | `property ParquetSharp.ColumnDescriptor ColumnDescriptor { get; }` | ✓ | ✓ |
| `ColumnWriter` | `property int ColumnIndex { get; }` | ✓ | ✓ |
| `ColumnWriter` | `property Type ElementType { get; }` | ✓ | ✓ |
| `ColumnWriter` | `property ParquetSharp.LogicalTypeFactory LogicalTypeFactory { get; }` | ✓ | ✓ |
| `ColumnWriter` | `property ParquetSharp.LogicalWriteConverterFactory LogicalWriteConverterFactory { get; }` | ✓ | ✓ |
| `ColumnWriter` | `property long RowWritten { get; }` | ✓ | ✓ |
| `ColumnWriter` | `property ParquetSharp.PhysicalType Type { get; }` | ✓ | ✓ |
| `ColumnWriter` | `property ParquetSharp.WriterProperties WriterProperties { get; }` | ✓ | ✓ |

In ParquetSharpRust, `Close` accepts an optional `CancellationToken`.
