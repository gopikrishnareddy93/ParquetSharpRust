# Column

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Column` | Type declaration (class) | ✓ | ✓ |
| `Column` | `Column(Type logicalSystemType, string name, ParquetSharp.LogicalType logicalTypeOverride)` | ✓ | ✓ |
| `Column` | `Column(Type logicalSystemType, string name, ParquetSharp.LogicalType logicalTypeOverride, int length)` | ✓ | ✓ |
| `Column` | `Column(Type logicalSystemType, string name, ParquetSharp.LogicalType logicalTypeOverride, int length, int fieldId)` | ✓ | ✓ |
| `Column` | `ParquetSharp.Schema.Node CreateSchemaNode()` | ✓ | ✓ |
| `Column` | `static ParquetSharp.Schema.GroupNode CreateSchemaNode(ParquetSharp.Column[] columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, string nodeName)` | ✓ | ✓ |
| `Column` | `static ParquetSharp.Schema.GroupNode CreateSchemaNode(ParquetSharp.Column[] columns, string nodeName)` | ✓ | ✓ |
| `Column` | `static ParquetSharp.Schema.GroupNode CreateSchemaNode(ReadOnlySpan<ParquetSharp.Column> columns, ParquetSharp.LogicalTypeFactory logicalTypeFactory, string nodeName)` | ✗ | ✓ |
| `Column` | `static ParquetSharp.Schema.GroupNode CreateSchemaNode(ReadOnlySpan<ParquetSharp.Column> columns, string nodeName)` | ✗ | ✓ |
| `Column` | `ParquetSharp.Schema.Node CreateSchemaNode(ParquetSharp.LogicalTypeFactory typeFactory)` | ✓ | ✓ |
| `Column` | `readonly int FieldId` | ✓ | ✓ |
| `Column` | `readonly int Length` | ✓ | ✓ |
| `Column` | `readonly Type LogicalSystemType` | ✓ | ✓ |
| `Column` | `readonly ParquetSharp.LogicalType LogicalTypeOverride` | ✓ | ✓ |
| `Column` | `readonly string Name` | ✓ | ✓ |
