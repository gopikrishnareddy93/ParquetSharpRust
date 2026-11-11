# Schema.PrimitiveNode

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.Schema.Node](Node.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Schema.PrimitiveNode` | Type declaration (class) | ✓ | ✓ |
| `Schema.PrimitiveNode` | `PrimitiveNode(string name, ParquetSharp.Repetition repetition, ParquetSharp.LogicalType logicalType, ParquetSharp.PhysicalType physicalType, int primitiveLength)` | ✓ | ✓ |
| `Schema.PrimitiveNode` | `PrimitiveNode(string name, ParquetSharp.Repetition repetition, ParquetSharp.LogicalType logicalType, ParquetSharp.PhysicalType physicalType, int primitiveLength, int fieldId)` | ✓ | ✓ |
| `Schema.PrimitiveNode` | `ParquetSharp.Schema.Node DeepClone()` | ✓ | ✓ |
| `Schema.PrimitiveNode` | `bool Equals(ParquetSharp.Schema.Node other)` | ✗ | ✓ |
| `Schema.PrimitiveNode` | `string ToString()` | ✓ | ✓ |
| `Schema.PrimitiveNode` | `property ParquetSharp.ColumnOrder ColumnOrder { get; }` | ✓ | ✓ |
| `Schema.PrimitiveNode` | `property ParquetSharp.PhysicalType PhysicalType { get; }` | ✓ | ✓ |
| `Schema.PrimitiveNode` | `property int TypeLength { get; }` | ✓ | ✓ |
