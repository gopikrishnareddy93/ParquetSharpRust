# ColumnReader

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ColumnReader` | Type declaration (class) | ✓ | ✓ |
| `ColumnReader` | `TReturn Apply<TReturn>(ParquetSharp.IColumnReaderVisitor<TReturn> visitor)` | ✓ | ✓ |
| `ColumnReader` | `void Dispose()` | ✓ | ✓ |
| `ColumnReader` | `ParquetSharp.LogicalColumnReader<TElement> LogicalReaderOverride<TElement>(int bufferLength)` | ✓ | ✓ |
| `ColumnReader` | `ParquetSharp.LogicalColumnReader LogicalReader(bool useNesting, int bufferLength)` | ✓ | ✓ |
| `ColumnReader` | `ParquetSharp.LogicalColumnReader LogicalReader(int bufferLength)` | ✓ | ✓ |
| `ColumnReader` | `ParquetSharp.LogicalColumnReader<TElement> LogicalReader<TElement>(int bufferLength)` | ✓ | ✓ |
| `ColumnReader` | `long Skip(long numRowsToSkip)` | ✓ | ✓ |
| `ColumnReader` | `property ParquetSharp.ColumnDescriptor ColumnDescriptor { get; }` | ✓ | ✓ |
| `ColumnReader` | `property int ColumnIndex { get; }` | ✓ | ✓ |
| `ColumnReader` | `property Type ElementType { get; }` | ✓ | ✓ |
| `ColumnReader` | `property bool HasNext { get; }` | ✓ | ✓ |
| `ColumnReader` | `property ParquetSharp.LogicalReadConverterFactory LogicalReadConverterFactory { get; }` | ✓ | ✓ |
| `ColumnReader` | `property ParquetSharp.LogicalTypeFactory LogicalTypeFactory { get; }` | ✓ | ✓ |
| `ColumnReader` | `property ParquetSharp.PhysicalType Type { get; }` | ✓ | ✓ |
