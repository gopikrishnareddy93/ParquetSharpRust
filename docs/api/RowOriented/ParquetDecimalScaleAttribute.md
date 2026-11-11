# RowOriented.ParquetDecimalScaleAttribute

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `Attribute` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `RowOriented.ParquetDecimalScaleAttribute` | Type declaration (class) | ✓ | ✓ |
| `RowOriented.ParquetDecimalScaleAttribute` | `ParquetDecimalScaleAttribute(int scale)` | ✓ | ✓ |
| `RowOriented.ParquetDecimalScaleAttribute` | `readonly int Scale` | ✓ | ✓ |

Inferred writers require this attribute on `decimal` and `decimal?` members and generate `LogicalType.Decimal(29, Scale)`. Supported scales are 0-28. Applying it to a non-decimal member fails when inferring columns. Explicit `Column[]` definitions bypass the attribute, including its scale, and can supply a different decimal precision/scale. Explicit column names change only names, not decimal annotations. Readers use the file's decimal annotation, not this attribute.
