# Compression

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `Enum` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Compression` | Type declaration (enum) | ✓ | ✓ |
| `Compression` | `const ParquetSharp.Compression Brotli = 3` | ✓ | ✓ |
| `Compression` | `const ParquetSharp.Compression Bz2 = 8` | ✓ | ✗ |
| `Compression` | `const ParquetSharp.Compression Gzip = 2` | ✓ | ✓ |
| `Compression` | `const ParquetSharp.Compression Lz4 = 5` | ✓ | ✓ |
| `Compression` | `const ParquetSharp.Compression Lz4Frame = 6` | ✓ | ✓ |
| `Compression` | `const ParquetSharp.Compression Lz4Hadoop = 9` | ✓ | ✗ |
| `Compression` | `const ParquetSharp.Compression Lzo = 7` | ✓ | ✗ |
| `Compression` | `const ParquetSharp.Compression Snappy = 1` | ✓ | ✓ |
| `Compression` | `const ParquetSharp.Compression Uncompressed = 0` | ✓ | ✓ |
| `Compression` | `const ParquetSharp.Compression Zstd = 4` | ✓ | ✓ |

All enum constants are present for source and metadata compatibility. `Uncompressed`, `Snappy`, `Gzip`, `Brotli`, `Zstd`, `Lz4`, and `Lz4Frame` (`LZ4_RAW`) are supported for reading and writing (`ColumnChunkMetaData.Compression` reports `LZ4_RAW` columns as `Compression.Lz4`, matching ParquetSharp); selecting `Bz2`, `Lz4Hadoop`, or `Lzo` on a writer throws `NotSupportedException`.
