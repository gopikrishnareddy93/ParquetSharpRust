# ColumnIndex<TValue>

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.ColumnIndex](ColumnIndex.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ColumnIndex<TValue>` | Type declaration (class) | ✗ | ✓ |
| `ColumnIndex<TValue>` | `TValue GetMaxValue(int pageIndex)` | ✗ | ✓ |
| `ColumnIndex<TValue>` | `TValue GetMinValue(int pageIndex)` | ✗ | ✓ |
| `ColumnIndex<TValue>` | `bool TryGetMaxValue(int pageIndex, out TValue value)` | ✗ | ✓ |
| `ColumnIndex<TValue>` | `bool TryGetMinValue(int pageIndex, out TValue value)` | ✗ | ✓ |
| `ColumnIndex<TValue>` | `property IReadOnlyList<TValue> MaxValues { get; }` | ✗ | ✓ |
| `ColumnIndex<TValue>` | `property IReadOnlyList<TValue> MinValues { get; }` | ✗ | ✓ |
