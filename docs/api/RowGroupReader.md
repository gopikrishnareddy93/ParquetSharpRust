# RowGroupReader

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `RowGroupReader` | Type declaration (class) | ✓ | ✓ |
| `RowGroupReader` | `ParquetSharp.ColumnReader Column(int i)` | ✓ | ✓ |
| `RowGroupReader` | `void Dispose()` | ✓ | ✓ |
| `RowGroupReader` | `ParquetSharp.BloomFilter? GetBloomFilter(int columnIndex)` | ✓ | ✓ |
| `RowGroupReader` | `ParquetSharp.ColumnIndex? GetColumnIndex(int i)` | ✗ | ✓ |
| `RowGroupReader` | `ParquetSharp.OffsetIndex? GetOffsetIndex(int i)` | ✗ | ✓ |
| `RowGroupReader` | `ParquetSharp.VariantValue?[] ReadVariant(ParquetSharp.Schema.GroupNode variantNode)` | ✗ | ✓ |
| `RowGroupReader` | `ParquetSharp.VariantValue?[] ReadVariant(int fieldIndex)` | ✗ | ✓ |
| `RowGroupReader` | `ParquetSharp.VariantValue?[] ReadVariant(string name)` | ✗ | ✓ |
| `RowGroupReader` | `property ParquetSharp.RowGroupMetaData MetaData { get; }` | ✓ | ✓ |

`ReadVariant` reads both non-shredded and shredded Variant `GroupNode`s (`LogicalType.Variant(...)`) and unshreds any `typed_value` subtrees into logical `VariantValue?[]` rows. Individual leaf columns (`metadata`, `value`, and shredded `typed_value` leaves) remain readable directly through `Column(int i)`.
