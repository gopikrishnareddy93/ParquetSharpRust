# IntervalLogicalType

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.LogicalType](LogicalType.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `IntervalLogicalType` | Type declaration (class) | ✓ | ✓ |

`LogicalType.Interval()` uses legacy Parquet `ConvertedType.Interval` on 12-byte `FIXED_LEN_BYTE_ARRAY` storage with `SortOrder.Unknown`. Unlike ParquetSharp's default `LogicalTypeFactory` (which rejects `IntervalLogicalType` without a custom mapping), `ParquetSharpRust` maps `Interval` columns to 12-byte `byte[]` for logical column and row/tuple reads and writes.
