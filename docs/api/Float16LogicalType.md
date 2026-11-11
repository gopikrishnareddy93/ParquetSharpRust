# Float16LogicalType

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.LogicalType](LogicalType.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Float16LogicalType` | Type declaration (class) | ✓ | ✓ |

`LogicalType.Float16()` maps `Half` and `Half?` to 2-byte `FIXED_LEN_BYTE_ARRAY` storage with `SortOrder.Signed`, matching ParquetSharp across column, row/tuple, nested, encrypted, and Arrow (`HalfFloat`) APIs.
