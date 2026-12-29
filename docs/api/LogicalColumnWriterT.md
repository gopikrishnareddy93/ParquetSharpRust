# LogicalColumnWriter<TElement>

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.LogicalColumnWriter](LogicalColumnWriter.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `LogicalColumnWriter<TElement>` | Type declaration (class) | ✓ | ✓ |
| `LogicalColumnWriter<TElement>` | `TReturn Apply<TReturn>(ParquetSharp.ILogicalColumnWriterVisitor<TReturn> visitor)` | ✓ | ✓ |
| `LogicalColumnWriter<TElement>` | `void Dispose()` | ✓ | ✓ |
| `LogicalColumnWriter<TElement>` | `void WriteBatch(TElement[] values)` | ✓ | ✓ |
| `LogicalColumnWriter<TElement>` | `void WriteBatch(TElement[] values, CancellationToken cancellationToken)` | ✗ | ✓ |
| `LogicalColumnWriter<TElement>` | `void WriteBatch(TElement[] values, int start, int length)` | ✓ | ✓ |
| `LogicalColumnWriter<TElement>` | `void WriteBatch(TElement[] values, int start, int length, CancellationToken cancellationToken)` | ✗ | ✓ |
| `LogicalColumnWriter<TElement>` | `void WriteBatch(ReadOnlySpan<TElement> values)` | ✓ | ✓ |
| `LogicalColumnWriter<TElement>` | `void WriteBatch(ReadOnlySpan<TElement> values, CancellationToken cancellationToken)` | ✗ | ✓ |
