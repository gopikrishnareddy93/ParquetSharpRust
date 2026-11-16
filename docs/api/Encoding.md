# Encoding

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `Enum` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Encoding` | Type declaration (enum) | ✓ | ✓ |
| `Encoding` | `const ParquetSharp.Encoding Alp = 10` | ✗ | ✓ |
| `Encoding` | `const ParquetSharp.Encoding BitPacked = 4` | ✓ | ✗ |
| `Encoding` | `const ParquetSharp.Encoding ByteStreamSplit = 9` | ✓ | ✓ |
| `Encoding` | `const ParquetSharp.Encoding DeltaBinaryPacked = 5` | ✓ | ✓ |
| `Encoding` | `const ParquetSharp.Encoding DeltaByteArray = 7` | ✓ | ✓ |
| `Encoding` | `const ParquetSharp.Encoding DeltaLengthByteArray = 6` | ✓ | ✓ |
| `Encoding` | `const ParquetSharp.Encoding Plain = 0` | ✓ | ✓ |
| `Encoding` | `const ParquetSharp.Encoding PlainDictionary = 2` | ✓ | ✓ |
| `Encoding` | `const ParquetSharp.Encoding Rle = 3` | ✓ | ✓ |
| `Encoding` | `const ParquetSharp.Encoding RleDictionary = 8` | ✓ | ✓ |
| `Encoding` | `const ParquetSharp.Encoding Undefined = 10` (`11` in `ParquetSharpRust`) | ✓ | ✓ |
| `Encoding` | `const ParquetSharp.Encoding Unknown = 999` | ✓ | ✓ |

The enum values match Apache Parquet `parquet.thrift` (`Alp = 10`, with `Undefined = 11` shifted from ParquetSharp 25.0.1's `10` and `Unknown = 999`). Supported fallback choices are `Plain`, `Rle`, `DeltaBinaryPacked`, `DeltaLengthByteArray`, `DeltaByteArray`, `ByteStreamSplit`, and `Alp`; `BitPacked` is deprecated and rejected. Dictionary encodings are selected with dictionary settings, not the fallback encoding setter.
