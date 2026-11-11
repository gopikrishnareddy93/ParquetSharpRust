# VariantLogicalType

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.LogicalType](LogicalType.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `VariantLogicalType` | Type declaration (class) | ✗ | ✓ |
| `VariantLogicalType` | `const sbyte DefaultSpecificationVersion = 1` | ✗ | ✓ |
| `VariantLogicalType` | `property sbyte SpecificationVersion { get; }` | ✗ | ✓ |

Matches the `VariantLogicalType` API added in upstream ParquetSharp after 25.0.1. Annotate a `Schema.GroupNode` with `LogicalType.Variant()` for non-shredded (`metadata` + `value`) or shredded (`metadata` + optional `value` + optional `typed_value`) Variant columns.
