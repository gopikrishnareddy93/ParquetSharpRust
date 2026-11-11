# Int96

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `ValueType` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Int96` | Type declaration (struct) | ✓ | ✓ |
| `Int96` | `Int96(int a, int b, int c)` | ✓ | ✓ |
| `Int96` | `bool Equals(ParquetSharp.Int96 other)` | ✓ | ✓ |
| `Int96` | `bool Equals(object obj)` | ✗ | ✓ |
| `Int96` | `int GetHashCode()` | ✗ | ✓ |
| `Int96` | `string ToString()` | ✓ | ✓ |
| `Int96` | `readonly int A` | ✓ | ✓ |
| `Int96` | `readonly int B` | ✓ | ✓ |
| `Int96` | `readonly int C` | ✓ | ✓ |

The three-word scalar layout matches the reference. `PhysicalType.Int96` columns can be read and written through `ColumnReader<Int96>`, `ColumnWriter<Int96>`, `LogicalColumnReader<Int96>`, and `LogicalColumnWriter<Int96>`, and `Arrow.FileReader` coerces `INT96` columns to `TimestampArray` using `ArrowReaderProperties.CoerceInt96TimestampUnit`.
