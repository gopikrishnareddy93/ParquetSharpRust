# Schema.ColumnPath

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Schema.ColumnPath` | Type declaration (class) | ✓ | ✓ |
| `Schema.ColumnPath` | `ColumnPath(ParquetSharp.Schema.Node node)` | ✓ | ✓ |
| `Schema.ColumnPath` | `ColumnPath(string dotString)` | ✓ | ✓ |
| `Schema.ColumnPath` | `ColumnPath(string[] dotVector)` | ✓ | ✓ |
| `Schema.ColumnPath` | `ColumnPath(ReadOnlySpan<string> dotVector)` | ✗ | ✓ |
| `Schema.ColumnPath` | `void Dispose()` | ✓ | ✓ |
| `Schema.ColumnPath` | `ParquetSharp.Schema.ColumnPath Extend(string nodeName)` | ✓ | ✓ |
| `Schema.ColumnPath` | `string ToDotString()` | ✓ | ✓ |
| `Schema.ColumnPath` | `string[] ToDotVector()` | ✓ | ✓ |
| `Schema.ColumnPath` | `string ToString()` | ✓ | ✓ |
