# NullLogicalType

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.LogicalType](LogicalType.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `NullLogicalType` | Type declaration (class) | ✓ | ✓ |

`LogicalType.Null()` (`LogicalTypeEnum.Nil`) represents the Parquet `UNKNOWN` (always-null) logical annotation with `SortOrder.Unknown`. Matching ParquetSharp, `LogicalTypeFactory.GetSystemTypes` requires `Null` columns to be optional (`Repetition.Optional`) and maps them to the nullable CLR counterpart of the underlying physical type (such as `int?` for `PhysicalType.Int32`).
