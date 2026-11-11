# LogicalRead

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `LogicalRead` | Type declaration (class) | ✓ | ✓ |
| `LogicalRead` | `static void ConvertByteArray(ReadOnlySpan<ParquetSharp.ByteArray> source, ReadOnlySpan<short> defLevels, Span<byte[]> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDateOnly(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<DateOnly?> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDateOnly(ReadOnlySpan<int> source, Span<DateOnly> destination)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDateTimeMicros(ReadOnlySpan<long> source, ReadOnlySpan<short> defLevels, Span<DateTime?> destination, short definedLevel, DateTimeKind kind)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDateTimeMicros(ReadOnlySpan<long> source, Span<DateTime> destination, DateTimeKind kind)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDateTimeMillis(ReadOnlySpan<long> source, ReadOnlySpan<short> defLevels, Span<DateTime?> destination, short definedLevel, DateTimeKind kind)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDateTimeMillis(ReadOnlySpan<long> source, Span<DateTime> destination, DateTimeKind kind)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDecimal128(ReadOnlySpan<ParquetSharp.FixedLenByteArray> source, ReadOnlySpan<short> defLevels, Span<decimal?> destination, decimal multiplier, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDecimal128(ReadOnlySpan<ParquetSharp.FixedLenByteArray> source, Span<decimal> destination, decimal multiplier)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDecimal32(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<decimal?> destination, decimal multiplier, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDecimal32(ReadOnlySpan<int> source, Span<decimal> destination, decimal multiplier)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDecimal64(ReadOnlySpan<long> source, ReadOnlySpan<short> defLevels, Span<decimal?> destination, decimal multiplier, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDecimal64(ReadOnlySpan<long> source, Span<decimal> destination, decimal multiplier)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDecimal(ReadOnlySpan<ParquetSharp.FixedLenByteArray> source, ReadOnlySpan<short> defLevels, Span<decimal?> destination, decimal multiplier, int typeLength, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertDecimal(ReadOnlySpan<ParquetSharp.FixedLenByteArray> source, Span<decimal> destination, decimal multiplier, int typeLength)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertHalf(ReadOnlySpan<ParquetSharp.FixedLenByteArray> source, ReadOnlySpan<short> defLevels, Span<Half?> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertHalf(ReadOnlySpan<ParquetSharp.FixedLenByteArray> source, Span<Half> destination)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertInt16(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<short?> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertInt16(ReadOnlySpan<int> source, Span<short> destination)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertInt8(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<sbyte?> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertInt8(ReadOnlySpan<int> source, Span<sbyte> destination)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertNative<TValue>(ReadOnlySpan<TValue> source, ReadOnlySpan<short> defLevels, Span<TValue?> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertNative<TValue>(ReadOnlySpan<TValue> source, Span<TValue> destination)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertString(ReadOnlySpan<ParquetSharp.ByteArray> source, ReadOnlySpan<short> defLevels, Span<string> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertString(ReadOnlySpan<ParquetSharp.ByteArray> source, ReadOnlySpan<short> defLevels, Span<string> destination, short definedLevel, ParquetSharp.ByteArrayReaderCache<ParquetSharp.ByteArray, string> byteArrayCache)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertTimeOnlyMicros(ReadOnlySpan<long> source, ReadOnlySpan<short> defLevels, Span<TimeOnly?> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertTimeOnlyMicros(ReadOnlySpan<long> source, Span<TimeOnly> destination)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertTimeOnlyMillis(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<TimeOnly?> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertTimeOnlyMillis(ReadOnlySpan<int> source, Span<TimeOnly> destination)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertTimeSpanMicros(ReadOnlySpan<long> source, ReadOnlySpan<short> defLevels, Span<TimeSpan?> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertTimeSpanMicros(ReadOnlySpan<long> source, Span<TimeSpan> destination)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertTimeSpanMillis(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<TimeSpan?> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertTimeSpanMillis(ReadOnlySpan<int> source, Span<TimeSpan> destination)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertUInt16(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<ushort?> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertUInt16(ReadOnlySpan<int> source, Span<ushort> destination)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertUInt8(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<byte?> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertUInt8(ReadOnlySpan<int> source, Span<byte> destination)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertUuid(ReadOnlySpan<ParquetSharp.FixedLenByteArray> source, ReadOnlySpan<short> defLevels, Span<Guid?> destination, short definedLevel)` | ✓ | ✓ |
| `LogicalRead` | `static void ConvertUuid(ReadOnlySpan<ParquetSharp.FixedLenByteArray> source, Span<Guid> destination)` | ✓ | ✓ |
| `LogicalRead` | `static Delegate GetDirectReader<TTLogical, TTPhysical>()` | ✓ | ✓ |
| `LogicalRead` | `static Delegate GetNativeConverter<TTLogical, TTPhysical>()` | ✓ | ✓ |
| `LogicalRead` | `static Delegate GetNullableNativeConverter<TTLogical, TTPhysical>()` | ✓ | ✓ |
| `LogicalRead` | `static bool IsCacheValid(ParquetSharp.ByteArrayReaderCache<ParquetSharp.ByteArray, string> byteArrayCache, ParquetSharp.ByteArray byteArray, string str)` | ✓ | ✓ |
| `LogicalRead` | `static long ReadDirect<TPhys>(ParquetSharp.ColumnReader<TPhys> r, Span<TPhys> d)` | ✓ | ✓ |
| `LogicalRead` | `static byte[] ToByteArray(ParquetSharp.ByteArray byteArray)` | ✓ | ✓ |
| `LogicalRead` | `static DateOnly ToDateOnly(int source)` | ✓ | ✓ |
| `LogicalRead` | `static long ToDateTimeMicrosTicks(long source)` | ✓ | ✓ |
| `LogicalRead` | `static DateTime ToDateTimeMicros(long source)` | ✓ | ✓ |
| `LogicalRead` | `static DateTime ToDateTimeMicros(long source, DateTimeKind kind)` | ✗ | ✓ |
| `LogicalRead` | `static long ToDateTimeMillisTicks(long source)` | ✓ | ✓ |
| `LogicalRead` | `static DateTime ToDateTimeMillis(long source)` | ✓ | ✓ |
| `LogicalRead` | `static DateTime ToDateTimeMillis(long source, DateTimeKind kind)` | ✗ | ✓ |
| `LogicalRead` | `static decimal ToDecimal(ParquetSharp.FixedLenByteArray source, decimal multiplier)` | ✓ | ✓ |
| `LogicalRead` | `static decimal ToDecimal(ParquetSharp.FixedLenByteArray source, decimal multiplier, int typeLength)` | ✗ | ✓ |
| `LogicalRead` | `static Half ToHalf(ParquetSharp.FixedLenByteArray source)` | ✓ | ✓ |
| `LogicalRead` | `static string ToString(ParquetSharp.ByteArray byteArray)` | ✓ | ✓ |
| `LogicalRead` | `static string ToString(ParquetSharp.ByteArray byteArray, ParquetSharp.ByteArrayReaderCache<ParquetSharp.ByteArray, string> byteArrayCache)` | ✓ | ✓ |
| `LogicalRead` | `static TimeOnly ToTimeOnlyMicros(long source)` | ✓ | ✓ |
| `LogicalRead` | `static TimeOnly ToTimeOnlyMillis(int source)` | ✓ | ✓ |
| `LogicalRead` | `static TimeSpan ToTimeSpanMicros(long source)` | ✓ | ✓ |
| `LogicalRead` | `static TimeSpan ToTimeSpanMillis(int source)` | ✓ | ✓ |
| `LogicalRead` | `static Guid ToUuid(ParquetSharp.FixedLenByteArray source)` | ✓ | ✓ |
| `LogicalRead` | `const long DateTimeOffset = 621355968000000000` | ✓ | ✓ |
