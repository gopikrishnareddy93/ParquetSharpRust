# SchemaDescriptor

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `SchemaDescriptor` | Type declaration (class) | ✓ | ✓ |
| `SchemaDescriptor` | `int ColumnIndex(ParquetSharp.Schema.Node node)` | ✓ | ✓ |
| `SchemaDescriptor` | `int ColumnIndex(string path)` | ✓ | ✓ |
| `SchemaDescriptor` | `ParquetSharp.Schema.Node ColumnRoot(int i)` | ✓ | ✓ |
| `SchemaDescriptor` | `ParquetSharp.ColumnDescriptor Column(int i)` | ✓ | ✓ |
| `SchemaDescriptor` | `property ParquetSharp.Schema.GroupNode GroupNode { get; }` | ✓ | ✓ |
| `SchemaDescriptor` | `property string Name { get; }` | ✓ | ✓ |
| `SchemaDescriptor` | `property int NumColumns { get; }` | ✓ | ✓ |
| `SchemaDescriptor` | `property ParquetSharp.Schema.Node SchemaRoot { get; }` | ✓ | ✓ |

Nested schemas retain their group hierarchy. Column indices follow depth-first leaf order; string lookups match full dot paths, node lookups use descriptor-owned leaf identity, and `ColumnRoot` returns the leaf's top-level ancestor. Snapshots remain usable after their file is disposed.
