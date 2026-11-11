# LogicalTypeFactory

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `LogicalTypeFactory` | Type declaration (class) | ✓ | ✓ |
| `LogicalTypeFactory` | `LogicalTypeFactory()` | ✓ | ✓ |
| `LogicalTypeFactory` | `LogicalTypeFactory(IReadOnlyDictionary<Type, ValueTuple<ParquetSharp.LogicalType, ParquetSharp.Repetition, ParquetSharp.PhysicalType>> primitiveMapping)` | ✓ | ✓ |
| `LogicalTypeFactory` | `ValueTuple<Type, Type> GetSystemTypes(ParquetSharp.ColumnDescriptor descriptor)` | ✓ | ✓ |
| `LogicalTypeFactory` | `ValueTuple<Type, Type> GetSystemTypes(ParquetSharp.ColumnDescriptor descriptor, Type columnLogicalTypeOverride)` | ✓ | ✓ |
| `LogicalTypeFactory` | `ValueTuple<ParquetSharp.LogicalType, ParquetSharp.PhysicalType> GetTypesOverride(ParquetSharp.LogicalType logicalTypeOverride, ParquetSharp.LogicalType logicalType, ParquetSharp.PhysicalType physicalType)` | ✓ | ✓ |
| `LogicalTypeFactory` | `bool IsSupported(Type type)` | ✓ | ✓ |
| `LogicalTypeFactory` | `bool TryGetParquetTypes(Type logicalSystemType, out ValueTuple<ParquetSharp.LogicalType, ParquetSharp.Repetition, ParquetSharp.PhysicalType> entry)` | ✓ | ✓ |
| `LogicalTypeFactory` | `static readonly ParquetSharp.LogicalTypeFactory Default` | ✓ | ✓ |
| `LogicalTypeFactory` | `static readonly IReadOnlyDictionary<ParquetSharp.PhysicalType, Type> DefaultPhysicalTypeMapping` | ✓ | ✓ |
| `LogicalTypeFactory` | `static readonly IReadOnlyDictionary<Type, ValueTuple<ParquetSharp.LogicalType, ParquetSharp.Repetition, ParquetSharp.PhysicalType>> DefaultPrimitiveMapping` | ✓ | ✓ |
| `LogicalTypeFactory` | `property bool DateAsDateOnly { get; set; }` | ✓ | ✓ |
| `LogicalTypeFactory` | `property bool TimeAsTimeOnly { get; set; }` | ✓ | ✓ |
