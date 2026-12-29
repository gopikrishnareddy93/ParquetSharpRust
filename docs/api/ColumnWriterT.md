# ColumnWriter<TValue>

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Public members only; shared calls are shown without ParquetSharpRust-only optional parameters. Optional defaults and nullable-reference annotations are omitted.
Ticks compare API availability, not binary compatibility, behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.ColumnWriter](ColumnWriter.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ColumnWriter<TValue>` | Type declaration (class) | ✓ | ✓ |
| `ColumnWriter<TValue>` | `TReturn Apply<TReturn>(ParquetSharp.IColumnWriterVisitor<TReturn> visitor)` | ✓ | ✓ |
| `ColumnWriter<TValue>` | `void WriteBatchSpaced(int numValues, ReadOnlySpan<short> defLevels, ReadOnlySpan<short> repLevels, ReadOnlySpan<byte> validBits, long validBitsOffset, ReadOnlySpan<TValue> values)` | ✓ | ✓ |
| `ColumnWriter<TValue>` | `void WriteBatch(int numValues, ReadOnlySpan<short> defLevels, ReadOnlySpan<short> repLevels, ReadOnlySpan<TValue> values)` | ✓ | ✓ |
| `ColumnWriter<TValue>` | `void WriteBatch(ReadOnlySpan<TValue> values)` | ✓ | ✓ |
| `ColumnWriter<TValue>` | `property Type ElementType { get; }` | ✓ | ✓ |

The typed facade supports Boolean, Int32, Int64, Float, Double, ByteArray, and FixedLenByteArray physical columns. `WriteBatch` supports flat, optional-group, and repeated (`maxRepetitionLevel > 0`) columns when explicit definition and repetition levels are provided, while `WriteBatchSpaced` is supported for flat and optional-group (`maxRepetitionLevel == 0`) columns.

In ParquetSharpRust, `WriteBatch` and `WriteBatchSpaced` accept an optional `CancellationToken`.
