# ColumnWriter<TValue>

[Scope and compatibility](../compatibility-contract.md)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.ColumnWriter](ColumnWriter.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ColumnWriter<TValue>` | Type declaration (class) | ✓ | ✓ |
| `ColumnWriter<TValue>` | `TReturn Apply<TReturn>(ParquetSharp.IColumnWriterVisitor<TReturn> visitor)` | ✓ | ✓ |
| `ColumnWriter<TValue>` | `void WriteBatchSpaced(int numValues, ReadOnlySpan<short> defLevels, ReadOnlySpan<short> repLevels, ReadOnlySpan<byte> validBits, long validBitsOffset, ReadOnlySpan<TValue> values)` | ✓ | ✓ |
| `ColumnWriter<TValue>` | `void WriteBatch(int numValues, ReadOnlySpan<short> defLevels, ReadOnlySpan<short> repLevels, ReadOnlySpan<TValue> values)` | ✓ | ✓ |
| `ColumnWriter<TValue>` | `void WriteBatch(ReadOnlySpan<TValue> values)` | ✓ | ✓ |
| `ColumnWriter<TValue>` | `property Type ElementType { get; }` | ✓ | ✓ |

The typed facade supports Boolean, Int32, Int64, Float, Double, ByteArray, and FixedLenByteArray physical columns. Repeated/nested columns are not supported.
