# Schema.Node

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Schema.Node` | Type declaration (class) | ✓ | ✓ |
| `Schema.Node` | `ParquetSharp.Schema.Node DeepClone()` | ✓ | ✓ |
| `Schema.Node` | `void Dispose()` | ✓ | ✓ |
| `Schema.Node` | `bool Equals(ParquetSharp.Schema.Node other)` | ✓ | ✓ |
| `Schema.Node` | `bool Equals(object obj)` | ✗ | ✓ |
| `Schema.Node` | `int GetHashCode()` | ✗ | ✓ |
| `Schema.Node` | `property ParquetSharp.Schema.ConvertedType ConvertedType { get; }` | ✓ | ✓ |
| `Schema.Node` | `property int FieldId { get; }` | ✓ | ✓ |
| `Schema.Node` | `property ParquetSharp.LogicalType LogicalType { get; }` | ✓ | ✓ |
| `Schema.Node` | `property string Name { get; }` | ✓ | ✓ |
| `Schema.Node` | `property ParquetSharp.Schema.NodeType NodeType { get; }` | ✓ | ✓ |
| `Schema.Node` | `property ParquetSharp.Schema.Node Parent { get; }` | ✓ | ✓ |
| `Schema.Node` | `property ParquetSharp.Schema.ColumnPath Path { get; }` | ✓ | ✓ |
| `Schema.Node` | `property ParquetSharp.Repetition Repetition { get; }` | ✓ | ✓ |
