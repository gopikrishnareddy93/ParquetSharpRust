# ColumnReader<TValue>

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

`Skip` and `ElementType` are inherited from `ColumnReader` and usable on the typed
reader. Their declared-only differences below are intentional; no forwarding
members are needed for source compatibility.

Inherited members: [ParquetSharp.ColumnReader](ColumnReader.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ColumnReader<TValue>` | Type declaration (class) | ✓ | ✓ |
| `ColumnReader<TValue>` | `TReturn Apply<TReturn>(ParquetSharp.IColumnReaderVisitor<TReturn> visitor)` | ✓ | ✓ |
| `ColumnReader<TValue>` | `long ReadBatch(long batchSize, Span<TValue> values, out long valuesRead)` | ✓ | ✓ |
| `ColumnReader<TValue>` | `long ReadBatch(long batchSize, Span<short> defLevels, Span<short> repLevels, Span<TValue> values, out long valuesRead)` | ✓ | ✓ |
| `ColumnReader<TValue>` | `long Skip(long numRowsToSkip)` | ✓ | ✓ |
| `ColumnReader<TValue>` | `property Type ElementType { get; }` | ✓ | ✓ |
