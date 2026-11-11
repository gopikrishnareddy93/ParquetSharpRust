# Arrow.SchemaManifest

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Behavior and supported values: [Arrow bridge](README.md).

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Arrow.SchemaManifest` | Type declaration (class) | ✓ | ✓ |
| `Arrow.SchemaManifest` | `ParquetSharp.Arrow.SchemaField GetColumnField(int columnIndex)` | ✓ | ✓ |
| `Arrow.SchemaManifest` | `ParquetSharp.Arrow.SchemaField GetParent(ParquetSharp.Arrow.SchemaField field)` | ✓ | ✓ |
| `Arrow.SchemaManifest` | `ParquetSharp.Arrow.SchemaField SchemaField(int fieldIndex)` | ✓ | ✓ |
| `Arrow.SchemaManifest` | `property IReadOnlyList<ParquetSharp.Arrow.SchemaField> SchemaFields { get; }` | ✓ | ✓ |
