# LogicalColumnReader

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.LogicalColumnStream<ParquetSharp.ColumnReader>](LogicalColumnStreamT.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `LogicalColumnReader` | Type declaration (class) | ✓ | ✓ |
| `LogicalColumnReader` | `TReturn Apply<TReturn>(ParquetSharp.ILogicalColumnReaderVisitor<TReturn> visitor)` | ✓ | ✓ |
| `LogicalColumnReader` | `long Skip(long numRowsToSkip)` | ✓ | ✓ |
| `LogicalColumnReader` | `property bool HasNext { get; }` | ✓ | ✓ |
