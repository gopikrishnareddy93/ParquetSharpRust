# LogicalColumnReader<TElement>

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

`Skip` and `HasNext` are inherited from `LogicalColumnReader` and usable on the
typed reader. Their declared-only differences below are intentional; no
forwarding members are needed for source compatibility.

With the default conversion, `ReadBatch` can reuse decoded strings for repeated
values in flat, variable-length string columns. The cache is batch-local,
does not allocate on the managed heap, and stops reusing values when it sees
too few repeats.

Inherited members: [ParquetSharp.LogicalColumnReader](LogicalColumnReader.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `LogicalColumnReader<TElement>` | Type declaration (class) | ✓ | ✓ |
| `LogicalColumnReader<TElement>` | `TReturn Apply<TReturn>(ParquetSharp.ILogicalColumnReaderVisitor<TReturn> visitor)` | ✓ | ✓ |
| `LogicalColumnReader<TElement>` | `IEnumerator<TElement> GetEnumerator()` | ✓ | ✓ |
| `LogicalColumnReader<TElement>` | `TElement[] ReadAll(int rows)` | ✓ | ✓ |
| `LogicalColumnReader<TElement>` | `int ReadBatch(TElement[] destination, int start, int length)` | ✓ | ✓ |
| `LogicalColumnReader<TElement>` | `int ReadBatch(Span<TElement> destination)` | ✓ | ✓ |
| `LogicalColumnReader<TElement>` | `long Skip(long numRowsToSkip)` | ✓ | ✓ |
| `LogicalColumnReader<TElement>` | `property bool HasNext { get; }` | ✓ | ✓ |
