# LogicalWrite

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `LogicalWrite` | Type declaration (class) | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertByteArray(ReadOnlySpan<byte[]> source, Span<short> defLevels, Span<ParquetSharp.ByteArray> destination, short nullLevel, ParquetSharp.ByteBuffer byteBuffer)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDateOnly(ReadOnlySpan<DateOnly> source, Span<int> destination)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDateOnly(ReadOnlySpan<DateOnly?> source, Span<short> defLevels, Span<int> destination, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDateTimeMicros(ReadOnlySpan<DateTime> source, Span<long> destination)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDateTimeMicros(ReadOnlySpan<DateTime?> source, Span<short> defLevels, Span<long> destination, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDateTimeMillis(ReadOnlySpan<DateTime> source, Span<long> destination)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDateTimeMillis(ReadOnlySpan<DateTime?> source, Span<short> defLevels, Span<long> destination, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDecimal128(ReadOnlySpan<decimal> source, Span<ParquetSharp.FixedLenByteArray> destination, decimal multiplier, ParquetSharp.ByteBuffer byteBuffer)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDecimal128(ReadOnlySpan<decimal?> source, Span<short> defLevels, Span<ParquetSharp.FixedLenByteArray> destination, decimal multiplier, short nullLevel, ParquetSharp.ByteBuffer byteBuffer)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDecimal(ReadOnlySpan<decimal> source, Span<ParquetSharp.FixedLenByteArray> destination, decimal multiplier, ParquetSharp.ByteBuffer byteBuffer, int typeLength)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDecimal(ReadOnlySpan<decimal> source, Span<int> destination, decimal multiplier)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDecimal(ReadOnlySpan<decimal> source, Span<long> destination, decimal multiplier)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDecimal(ReadOnlySpan<decimal?> source, Span<short> defLevels, Span<ParquetSharp.FixedLenByteArray> destination, decimal multiplier, short nullLevel, ParquetSharp.ByteBuffer byteBuffer, int typeLength)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDecimal(ReadOnlySpan<decimal?> source, Span<short> defLevels, Span<int> destination, decimal multiplier, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertDecimal(ReadOnlySpan<decimal?> source, Span<short> defLevels, Span<long> destination, decimal multiplier, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertHalf(ReadOnlySpan<Half> source, Span<ParquetSharp.FixedLenByteArray> destination, ParquetSharp.ByteBuffer byteBuffer)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertHalf(ReadOnlySpan<Half?> source, Span<short> defLevels, Span<ParquetSharp.FixedLenByteArray> destination, short nullLevel, ParquetSharp.ByteBuffer byteBuffer)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertInt16(ReadOnlySpan<short> source, Span<int> destination)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertInt16(ReadOnlySpan<short?> source, Span<short> defLevels, Span<int> destination, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertInt8(ReadOnlySpan<sbyte?> source, Span<short> defLevels, Span<int> destination, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertInt8(ReadOnlySpan<sbyte> source, Span<int> destination)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertNative<TValue>(ReadOnlySpan<TValue> source, Span<TValue> destination)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertNative<TValue>(ReadOnlySpan<TValue?> source, Span<short> defLevels, Span<TValue> destination, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertString(ReadOnlySpan<string> source, Span<short> defLevels, Span<ParquetSharp.ByteArray> destination, short nullLevel, ParquetSharp.ByteBuffer byteBuffer)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertTimeOnlyMicros(ReadOnlySpan<TimeOnly?> source, Span<short> defLevels, Span<long> destination, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertTimeOnlyMicros(ReadOnlySpan<TimeOnly> source, Span<long> destination)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertTimeOnlyMillis(ReadOnlySpan<TimeOnly?> source, Span<short> defLevels, Span<int> destination, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertTimeOnlyMillis(ReadOnlySpan<TimeOnly> source, Span<int> destination)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertTimeSpanMicros(ReadOnlySpan<TimeSpan?> source, Span<short> defLevels, Span<long> destination, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertTimeSpanMicros(ReadOnlySpan<TimeSpan> source, Span<long> destination)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertTimeSpanMillis(ReadOnlySpan<TimeSpan?> source, Span<short> defLevels, Span<int> destination, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertTimeSpanMillis(ReadOnlySpan<TimeSpan> source, Span<int> destination)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertUInt16(ReadOnlySpan<ushort?> source, Span<short> defLevels, Span<int> destination, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertUInt16(ReadOnlySpan<ushort> source, Span<int> destination)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertUInt8(ReadOnlySpan<byte> source, Span<int> destination)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertUInt8(ReadOnlySpan<byte?> source, Span<short> defLevels, Span<int> destination, short nullLevel)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertUuid(ReadOnlySpan<Guid> source, Span<ParquetSharp.FixedLenByteArray> destination, ParquetSharp.ByteBuffer byteBuffer)` | ✓ | ✓ |
| `LogicalWrite` | `static void ConvertUuid(ReadOnlySpan<Guid?> source, Span<short> defLevels, Span<ParquetSharp.FixedLenByteArray> destination, short nullLevel, ParquetSharp.ByteBuffer byteBuffer)` | ✓ | ✓ |
| `LogicalWrite` | `static ParquetSharp.ByteArray FromByteArray(byte[] array, ParquetSharp.ByteBuffer byteBuffer)` | ✓ | ✓ |
| `LogicalWrite` | `static int FromDateOnly(DateOnly source)` | ✓ | ✓ |
| `LogicalWrite` | `static long FromDateTimeMicros(DateTime source)` | ✓ | ✓ |
| `LogicalWrite` | `static long FromDateTimeMillis(DateTime source)` | ✓ | ✓ |
| `LogicalWrite` | `static ParquetSharp.FixedLenByteArray FromDecimal(decimal source, decimal multiplier, ParquetSharp.ByteBuffer byteBuffer)` | ✓ | ✓ |
| `LogicalWrite` | `static ParquetSharp.FixedLenByteArray FromFixedLength<TValue>(in TValue value, ParquetSharp.ByteBuffer byteBuffer)` | ✓ | ✓ |
| `LogicalWrite` | `static ParquetSharp.ByteArray FromString(string str, ParquetSharp.ByteBuffer byteBuffer)` | ✓ | ✓ |
| `LogicalWrite` | `static long FromTimeOnlyMicros(TimeOnly source)` | ✓ | ✓ |
| `LogicalWrite` | `static int FromTimeOnlyMillis(TimeOnly source)` | ✓ | ✓ |
| `LogicalWrite` | `static long FromTimeSpanMicros(TimeSpan source)` | ✓ | ✓ |
| `LogicalWrite` | `static int FromTimeSpanMillis(TimeSpan source)` | ✓ | ✓ |
| `LogicalWrite` | `static ParquetSharp.FixedLenByteArray FromUuid(Guid uuid, ParquetSharp.ByteBuffer byteBuffer)` | ✓ | ✓ |
| `LogicalWrite` | `static Delegate GetNativeConverter<TTLogical, TTPhysical>()` | ✓ | ✓ |
| `LogicalWrite` | `static Delegate GetNullableNativeConverter<TTLogical, TTPhysical>()` | ✓ | ✓ |
| `LogicalWrite` | `const long DateTimeOffset = 621355968000000000` | ✓ | ✓ |
