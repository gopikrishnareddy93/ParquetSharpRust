# PhysicalType

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `Enum` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `PhysicalType` | Type declaration (enum) | ✓ | ✓ |
| `PhysicalType` | `const ParquetSharp.PhysicalType Boolean = 0` | ✓ | ✓ |
| `PhysicalType` | `const ParquetSharp.PhysicalType ByteArray = 6` | ✓ | ✓ |
| `PhysicalType` | `const ParquetSharp.PhysicalType Double = 5` | ✓ | ✓ |
| `PhysicalType` | `const ParquetSharp.PhysicalType FixedLenByteArray = 7` | ✓ | ✓ |
| `PhysicalType` | `const ParquetSharp.PhysicalType Float = 4` | ✓ | ✓ |
| `PhysicalType` | `const ParquetSharp.PhysicalType Int32 = 1` | ✓ | ✓ |
| `PhysicalType` | `const ParquetSharp.PhysicalType Int64 = 2` | ✓ | ✓ |
| `PhysicalType` | `const ParquetSharp.PhysicalType Int96 = 3` | ✓ | ✓ |
| `PhysicalType` | `const ParquetSharp.PhysicalType Undefined = 8` | ✓ | ✓ |

All physical types (`Boolean`, `Int32`, `Int64`, `Int96`, `Float`, `Double`, `ByteArray`, and `FixedLenByteArray`) are supported for column reading and writing.
