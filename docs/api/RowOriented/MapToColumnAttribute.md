# RowOriented.MapToColumnAttribute

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `Attribute` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `RowOriented.MapToColumnAttribute` | Type declaration (class) | ✓ | ✓ |
| `RowOriented.MapToColumnAttribute` | `MapToColumnAttribute(string columnName)` | ✓ | ✓ |
| `RowOriented.MapToColumnAttribute` | `readonly string ColumnName` | ✓ | ✓ |

Applies to fields and properties, including non-public members. Inferred writers use `ColumnName` instead of the CLR member name; explicit `columnNames` or `Column[]` override it. Reading with any mappings requires mappings on every selected member, with unique, non-empty names. Each name must identify exactly one file column (ordinal, case-sensitive matching). Mapped reads can reorder or project columns; unmapped reads remain positional.
