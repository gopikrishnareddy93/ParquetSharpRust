# LogicalReadConverterFactory

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `LogicalReadConverterFactory` | Type declaration (class) | ✓ | ✓ |
| `LogicalReadConverterFactory` | `LogicalReadConverterFactory()` | ✓ | ✓ |
| `LogicalReadConverterFactory` | `Delegate GetConverter<TLogical, TPhysical>(ParquetSharp.ColumnDescriptor columnDescriptor, ParquetSharp.ColumnChunkMetaData columnChunkMetaData)` | ✓ | ✓ |
| `LogicalReadConverterFactory` | `Delegate GetDirectReader<TLogical, TPhysical>()` | ✓ | ✓ |
| `LogicalReadConverterFactory` | `static readonly ParquetSharp.LogicalReadConverterFactory Default` | ✓ | ✓ |
