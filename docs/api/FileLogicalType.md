# FileLogicalType

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.LogicalType](LogicalType.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `FileLogicalType` | Type declaration (class) | ✗ | ✓ |

Annotate a `Schema.GroupNode` with `LogicalType.File()` for Parquet 2.14.0 external file reference groups (`uri` required `STRING` leaf plus optional `offset`, `size`, and `data` fields).
