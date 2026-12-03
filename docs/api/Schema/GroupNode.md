# Schema.GroupNode

Schema trees are usable for construction and metadata traversal, not just signature inspection. Writer support covers required/optional groups, canonical three-level LIST/MAP groups, and non-shredded or shredded Variant groups (`LogicalType.Variant(...)`).

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.Schema.Node](Node.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Schema.GroupNode` | Type declaration (class) | ✓ | ✓ |
| `Schema.GroupNode` | `GroupNode(string name, ParquetSharp.Repetition repetition, IReadOnlyList<ParquetSharp.Schema.Node> fields, ParquetSharp.LogicalType logicalType)` | ✓ | ✓ |
| `Schema.GroupNode` | `GroupNode(string name, ParquetSharp.Repetition repetition, IReadOnlyList<ParquetSharp.Schema.Node> fields, ParquetSharp.LogicalType logicalType, int fieldId)` | ✓ | ✓ |
| `Schema.GroupNode` | `GroupNode(string name, ParquetSharp.Repetition repetition, ReadOnlySpan<ParquetSharp.Schema.Node> fields, ParquetSharp.LogicalType logicalType, int fieldId)` | ✗ | ✓ |
| `Schema.GroupNode` | `ParquetSharp.Schema.Node DeepClone()` | ✓ | ✓ |
| `Schema.GroupNode` | `bool Equals(ParquetSharp.Schema.Node other)` | ✗ | ✓ |
| `Schema.GroupNode` | `int FieldIndex(ParquetSharp.Schema.Node node)` | ✓ | ✓ |
| `Schema.GroupNode` | `int FieldIndex(string name)` | ✓ | ✓ |
| `Schema.GroupNode` | `ParquetSharp.Schema.Node Field(int i)` | ✓ | ✓ |
| `Schema.GroupNode` | `string ToString()` | ✓ | ✓ |
| `Schema.GroupNode` | `property int FieldCount { get; }` | ✓ | ✓ |
| `Schema.GroupNode` | `property ParquetSharp.Schema.Node[] Fields { get; }` | ✓ | ✓ |
