# ColumnDescriptor

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ColumnDescriptor` | Type declaration (class) | ✓ | ✓ |
| `ColumnDescriptor` | `TReturn Apply<TReturn>(ParquetSharp.LogicalTypeFactory typeFactory, ParquetSharp.IColumnDescriptorVisitor<TReturn> visitor)` | ✓ | ✓ |
| `ColumnDescriptor` | `TReturn Apply<TReturn>(ParquetSharp.LogicalTypeFactory typeFactory, Type columnLogicalTypeOverride, ParquetSharp.IColumnDescriptorVisitor<TReturn> visitor)` | ✓ | ✓ |
| `ColumnDescriptor` | `TReturn Apply<TReturn>(ParquetSharp.LogicalTypeFactory typeFactory, Type columnLogicalTypeOverride, bool useNesting, ParquetSharp.IColumnDescriptorVisitor<TReturn> visitor)` | ✓ | ✓ |
| `ColumnDescriptor` | `ValueTuple<Type, Type, Type> GetSystemTypes(ParquetSharp.LogicalTypeFactory typeFactory, Type columnLogicalTypeOverride)` | ✓ | ✓ |
| `ColumnDescriptor` | `ValueTuple<Type, Type, Type> GetSystemTypes(ParquetSharp.LogicalTypeFactory typeFactory, Type columnLogicalTypeOverride, bool useNesting)` | ✓ | ✓ |
| `ColumnDescriptor` | `property ParquetSharp.ColumnOrder ColumnOrder { get; }` | ✓ | ✓ |
| `ColumnDescriptor` | `property ParquetSharp.LogicalType LogicalType { get; }` | ✓ | ✓ |
| `ColumnDescriptor` | `property short MaxDefinitionLevel { get; }` | ✓ | ✓ |
| `ColumnDescriptor` | `property short MaxRepetitionLevel { get; }` | ✓ | ✓ |
| `ColumnDescriptor` | `property string Name { get; }` | ✓ | ✓ |
| `ColumnDescriptor` | `property ParquetSharp.Schema.ColumnPath Path { get; }` | ✓ | ✓ |
| `ColumnDescriptor` | `property ParquetSharp.PhysicalType PhysicalType { get; }` | ✓ | ✓ |
| `ColumnDescriptor` | `property ParquetSharp.Schema.Node SchemaNode { get; }` | ✓ | ✓ |
| `ColumnDescriptor` | `property ParquetSharp.SortOrder SortOrder { get; }` | ✓ | ✓ |
| `ColumnDescriptor` | `property int TypeLength { get; }` | ✓ | ✓ |
| `ColumnDescriptor` | `property int TypePrecision { get; }` | ✓ | ✓ |
| `ColumnDescriptor` | `property int TypeScale { get; }` | ✓ | ✓ |

`GetSystemTypes` and `Apply` support required and optional nested groups (`Nested<T>`), repeated leaves and `LIST` containers (`T[]`), and `Interval` (`byte[]`). With `useNesting: true`, the logical element type wraps each required or optional ancestor group (excluding the schema root) in `Nested<T>` and maps repeated leaves and canonical `LIST` containers to `T[]`. `MAP` key and value leaves are read and written individually at the leaf level rather than as a combined `KeyValuePair` element type.
