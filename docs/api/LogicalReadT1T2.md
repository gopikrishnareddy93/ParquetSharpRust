# LogicalRead<TLogical, TPhysical>

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `LogicalRead<TLogical, TPhysical>` | Type declaration (class) | ✓ | ✓ |
| `LogicalRead<TLogical, TPhysical>` | `static Delegate GetConverter(ParquetSharp.ColumnDescriptor columnDescriptor, ParquetSharp.ColumnChunkMetaData columnChunkMetaData)` | ✓ | ✓ |
| `LogicalRead<TLogical, TPhysical>` | `static Delegate GetDirectReader()` | ✓ | ✓ |
