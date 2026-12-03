using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TextEncoding = System.Text.Encoding;

namespace ParquetSharpRust;

public static class LogicalRead
{
    [InlineArray(16)]
    private struct FixedBytes16Buffer
    {
        private byte _element0;
    }

    public const long DateTimeOffset = 621355968000000000;

    public static void ConvertByteArray(ReadOnlySpan<ByteArray> source, ReadOnlySpan<short> defLevels, Span<byte[]> destination, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, static value => value.ToByteArray());

    public static void ConvertDateOnly(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<DateOnly?> destination, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, ToDateOnly);
    public static void ConvertDateOnly(ReadOnlySpan<int> source, Span<DateOnly> destination) =>
        ConvertRequired(source, destination, ToDateOnly);

    public static void ConvertDateTimeMicros(ReadOnlySpan<long> source, ReadOnlySpan<short> defLevels, Span<DateTime?> destination, short definedLevel, DateTimeKind kind = DateTimeKind.Unspecified) =>
        ConvertNullable(source, defLevels, destination, definedLevel, value => ToDateTimeMicros(value, kind));
    public static void ConvertDateTimeMicros(ReadOnlySpan<long> source, Span<DateTime> destination, DateTimeKind kind = DateTimeKind.Unspecified) =>
        ConvertRequired(source, destination, value => ToDateTimeMicros(value, kind));
    public static void ConvertDateTimeMillis(ReadOnlySpan<long> source, ReadOnlySpan<short> defLevels, Span<DateTime?> destination, short definedLevel, DateTimeKind kind = DateTimeKind.Unspecified) =>
        ConvertNullable(source, defLevels, destination, definedLevel, value => ToDateTimeMillis(value, kind));
    public static void ConvertDateTimeMillis(ReadOnlySpan<long> source, Span<DateTime> destination, DateTimeKind kind = DateTimeKind.Unspecified) =>
        ConvertRequired(source, destination, value => ToDateTimeMillis(value, kind));

    public static void ConvertDecimal128(ReadOnlySpan<FixedLenByteArray> source, ReadOnlySpan<short> defLevels, Span<decimal?> destination, decimal multiplier, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, value => ToDecimal(value, multiplier, 16));
    public static void ConvertDecimal128(ReadOnlySpan<FixedLenByteArray> source, Span<decimal> destination, decimal multiplier) =>
        ConvertRequired(source, destination, value => ToDecimal(value, multiplier, 16));
    public static void ConvertDecimal32(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<decimal?> destination, decimal multiplier, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, value => value * multiplier);
    public static void ConvertDecimal32(ReadOnlySpan<int> source, Span<decimal> destination, decimal multiplier) =>
        ConvertRequired(source, destination, value => value * multiplier);
    public static void ConvertDecimal64(ReadOnlySpan<long> source, ReadOnlySpan<short> defLevels, Span<decimal?> destination, decimal multiplier, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, value => value * multiplier);
    public static void ConvertDecimal64(ReadOnlySpan<long> source, Span<decimal> destination, decimal multiplier) =>
        ConvertRequired(source, destination, value => value * multiplier);
    public static void ConvertDecimal(ReadOnlySpan<FixedLenByteArray> source, ReadOnlySpan<short> defLevels, Span<decimal?> destination, decimal multiplier, int typeLength, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, value => ToDecimal(value, multiplier, typeLength));
    public static void ConvertDecimal(ReadOnlySpan<FixedLenByteArray> source, Span<decimal> destination, decimal multiplier, int typeLength) =>
        ConvertRequired(source, destination, value => ToDecimal(value, multiplier, typeLength));

    public static void ConvertHalf(ReadOnlySpan<FixedLenByteArray> source, ReadOnlySpan<short> defLevels, Span<Half?> destination, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, static value => ToHalf(value));
    public static void ConvertHalf(ReadOnlySpan<FixedLenByteArray> source, Span<Half> destination) =>
        ConvertRequired(source, destination, ToHalf);

    public static void ConvertInt16(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<short?> destination, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, static value => checked((short)value));
    public static void ConvertInt16(ReadOnlySpan<int> source, Span<short> destination) =>
        ConvertRequired(source, destination, static value => checked((short)value));
    public static void ConvertInt8(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<sbyte?> destination, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, static value => checked((sbyte)value));
    public static void ConvertInt8(ReadOnlySpan<int> source, Span<sbyte> destination) =>
        ConvertRequired(source, destination, static value => checked((sbyte)value));

    public static void ConvertNative<TValue>(ReadOnlySpan<TValue> source, ReadOnlySpan<short> defLevels, Span<TValue?> destination, short definedLevel) where TValue : struct =>
        ConvertNullable(source, defLevels, destination, definedLevel, static value => value);
    public static void ConvertNative<TValue>(ReadOnlySpan<TValue> source, Span<TValue> destination) =>
        source.CopyTo(destination);

    public static void ConvertString(ReadOnlySpan<ByteArray> source, ReadOnlySpan<short> defLevels, Span<string> destination, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, static value => ToString(value));
    public static void ConvertString(ReadOnlySpan<ByteArray> source, ReadOnlySpan<short> defLevels, Span<string> destination, short definedLevel, ByteArrayReaderCache<ByteArray, string> byteArrayCache) =>
        ConvertNullable(source, defLevels, destination, definedLevel, value => CachedString(value, byteArrayCache));

    public static void ConvertTimeOnlyMicros(ReadOnlySpan<long> source, ReadOnlySpan<short> defLevels, Span<TimeOnly?> destination, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, ToTimeOnlyMicros);
    public static void ConvertTimeOnlyMicros(ReadOnlySpan<long> source, Span<TimeOnly> destination) =>
        ConvertRequired(source, destination, ToTimeOnlyMicros);
    public static void ConvertTimeOnlyMillis(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<TimeOnly?> destination, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, ToTimeOnlyMillis);
    public static void ConvertTimeOnlyMillis(ReadOnlySpan<int> source, Span<TimeOnly> destination) =>
        ConvertRequired(source, destination, ToTimeOnlyMillis);
    public static void ConvertTimeSpanMicros(ReadOnlySpan<long> source, ReadOnlySpan<short> defLevels, Span<TimeSpan?> destination, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, ToTimeSpanMicros);
    public static void ConvertTimeSpanMicros(ReadOnlySpan<long> source, Span<TimeSpan> destination) =>
        ConvertRequired(source, destination, ToTimeSpanMicros);
    public static void ConvertTimeSpanMillis(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<TimeSpan?> destination, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, ToTimeSpanMillis);
    public static void ConvertTimeSpanMillis(ReadOnlySpan<int> source, Span<TimeSpan> destination) =>
        ConvertRequired(source, destination, ToTimeSpanMillis);

    public static void ConvertUInt16(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<ushort?> destination, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, static value => checked((ushort)value));
    public static void ConvertUInt16(ReadOnlySpan<int> source, Span<ushort> destination) =>
        ConvertRequired(source, destination, static value => checked((ushort)value));
    public static void ConvertUInt8(ReadOnlySpan<int> source, ReadOnlySpan<short> defLevels, Span<byte?> destination, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, static value => checked((byte)value));
    public static void ConvertUInt8(ReadOnlySpan<int> source, Span<byte> destination) =>
        ConvertRequired(source, destination, static value => checked((byte)value));
    public static void ConvertUuid(ReadOnlySpan<FixedLenByteArray> source, ReadOnlySpan<short> defLevels, Span<Guid?> destination, short definedLevel) =>
        ConvertNullable(source, defLevels, destination, definedLevel, ToUuid);
    public static void ConvertUuid(ReadOnlySpan<FixedLenByteArray> source, Span<Guid> destination) =>
        ConvertRequired(source, destination, ToUuid);

    public static Delegate GetDirectReader<TTLogical, TTPhysical>() =>
        (Func<TTPhysical, TTLogical>)ConvertValue<TTLogical, TTPhysical>;
    public static Delegate GetNativeConverter<TTLogical, TTPhysical>() =>
        GetDirectReader<TTLogical, TTPhysical>();
    public static Delegate GetNullableNativeConverter<TTLogical, TTPhysical>() where TTLogical : struct =>
        (Func<TTPhysical, TTLogical?>)ConvertNullableValue<TTLogical, TTPhysical>;
    public static bool IsCacheValid(ByteArrayReaderCache<ByteArray, string> byteArrayCache, ByteArray byteArray, string str) =>
        byteArrayCache.TryGetValue(byteArray, out var value) && string.Equals(value, str, StringComparison.Ordinal);
    public static long ReadDirect<TPhys>(ColumnReader<TPhys> r, Span<TPhys> d)
    {
        r.ReadBatch(d.Length, d, out var valuesRead);
        return valuesRead;
    }

    public static byte[] ToByteArray(ByteArray byteArray) => byteArray.ToByteArray();
    public static DateOnly ToDateOnly(int source) => DateOnly.FromDayNumber(checked(source + EpochDayNumber));
    public static long ToDateTimeMicrosTicks(long source) => checked(DateTimeOffset + source * 10);
    public static DateTime ToDateTimeMicros(long source) => ToDateTimeMicros(source, DateTimeKind.Unspecified);
    public static DateTime ToDateTimeMicros(long source, DateTimeKind kind) => new DateTime(ToDateTimeMicrosTicks(source), kind);
    public static long ToDateTimeMillisTicks(long source) => checked(DateTimeOffset + source * TimeSpan.TicksPerMillisecond);
    public static DateTime ToDateTimeMillis(long source) => ToDateTimeMillis(source, DateTimeKind.Unspecified);
    public static DateTime ToDateTimeMillis(long source, DateTimeKind kind) => new DateTime(ToDateTimeMillisTicks(source), kind);
    public static decimal ToDecimal(FixedLenByteArray source, decimal multiplier) => ToDecimal(source, multiplier, 16);
    public static unsafe decimal ToDecimal(FixedLenByteArray source, decimal multiplier, int typeLength)
    {
        if (typeLength <= 0) throw new ArgumentOutOfRangeException(nameof(typeLength));
        if (source.Pointer == IntPtr.Zero) throw new ArgumentNullException("pointer");
        if (typeLength <= 16)
        {
            var span = new ReadOnlySpan<byte>((void*)source.Pointer, typeLength);
            UInt128 raw = (sbyte)span[0] < 0 ? UInt128.MaxValue : UInt128.Zero;
            for (var i = 0; i < span.Length; ++i)
            {
                raw = (raw << 8) | span[i];
            }
            var negative = (sbyte)span[0] < 0;
            var magnitude = negative ? unchecked((UInt128)0 - raw) : raw;
            if (magnitude <= (((UInt128)1 << 96) - 1))
            {
                var unscaled = new decimal((int)(uint)magnitude, (int)(uint)(magnitude >> 32), (int)(uint)(magnitude >> 64), negative, 0);
                return unscaled * multiplier;
            }
            FixedBytes16Buffer stackBuffer = default;
            Span<byte> buf = stackBuffer;
            span.CopyTo(buf.Slice(0, typeLength));
            return (decimal)new BigInteger(buf.Slice(0, typeLength), isUnsigned: false, isBigEndian: true) * multiplier;
        }
        var bytes = ReadBytes(source.Pointer, typeLength);
        return (decimal)new BigInteger(bytes, isUnsigned: false, isBigEndian: true) * multiplier;
    }
    public static unsafe Half ToHalf(FixedLenByteArray source)
    {
        if (source.Pointer == IntPtr.Zero) throw new ArgumentNullException("pointer");
        return BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(new ReadOnlySpan<byte>((void*)source.Pointer, sizeof(ushort))));
    }
    public static string ToString(ByteArray byteArray) => TextEncoding.UTF8.GetString(byteArray.ToByteArray());
    public static string ToString(ByteArray byteArray, ByteArrayReaderCache<ByteArray, string> byteArrayCache) =>
        CachedString(byteArray, byteArrayCache);
    public static TimeOnly ToTimeOnlyMicros(long source) => new TimeOnly(checked(source * 10));
    public static TimeOnly ToTimeOnlyMillis(int source) => new TimeOnly(checked((long)source * TimeSpan.TicksPerMillisecond));
    public static TimeSpan ToTimeSpanMicros(long source) => TimeSpan.FromTicks(checked(source * 10));
    public static TimeSpan ToTimeSpanMillis(int source) => TimeSpan.FromTicks(checked((long)source * TimeSpan.TicksPerMillisecond));
    public static unsafe Guid ToUuid(FixedLenByteArray source)
    {
        if (source.Pointer == IntPtr.Zero) throw new ArgumentNullException("pointer");
        FixedBytes16Buffer stackBuffer = default;
        Span<byte> span = stackBuffer;
        new ReadOnlySpan<byte>((void*)source.Pointer, 16).CopyTo(span);
        return new Guid(span, bigEndian: true);
    }

    private static string CachedString(ByteArray source, ByteArrayReaderCache<ByteArray, string> cache)
    {
        if (cache == null) throw new ArgumentNullException(nameof(cache));
        if (cache.TryGetValue(source, out var result)) return result;
        return cache.Add(source, ToString(source));
    }

    private static TResult ConvertValue<TResult, TSource>(TSource value)
    {
        if (value is TResult result) return result;
        var targetType = Nullable.GetUnderlyingType(typeof(TResult)) ?? typeof(TResult);
        if (value is long nanos && targetType == typeof(DateTimeNanos))
            return (TResult)(object)new DateTimeNanos(nanos);
        if (value is long timeNanos && targetType == typeof(TimeSpanNanos))
            return (TResult)(object)new TimeSpanNanos(timeNanos);
        return (TResult)System.Convert.ChangeType(value!, typeof(TResult), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static TResult? ConvertNullableValue<TResult, TSource>(TSource value) where TResult : struct =>
        ConvertValue<TResult, TSource>(value);

    private static byte[] ReadBytes(IntPtr pointer, int length)
    {
        if (pointer == IntPtr.Zero) throw new ArgumentNullException(nameof(pointer));
        var bytes = new byte[length];
        Marshal.Copy(pointer, bytes, 0, length);
        return bytes;
    }

    private static void ConvertNullable<TSource, TDestination>(
        ReadOnlySpan<TSource> source,
        ReadOnlySpan<short> defLevels,
        Span<TDestination?> destination,
        short definedLevel,
        Func<TSource, TDestination> converter)
        where TDestination : struct
    {
        CheckDestinationLength(destination.Length, defLevels.Length, "Destination is shorter than definition levels.");
        var sourceIndex = 0;
        for (var index = 0; index < defLevels.Length; ++index)
            destination[index] = defLevels[index] == definedLevel ? converter(source[sourceIndex++]) : null;
    }

    private static void ConvertNullable<TSource, TDestination>(
        ReadOnlySpan<TSource> source,
        ReadOnlySpan<short> defLevels,
        Span<TDestination> destination,
        short definedLevel,
        Func<TSource, TDestination> converter)
    {
        CheckDestinationLength(destination.Length, defLevels.Length, "Destination is shorter than definition levels.");
        var sourceIndex = 0;
        for (var index = 0; index < defLevels.Length; ++index)
        {
            if (defLevels[index] != definedLevel)
            {
                destination[index] = default!;
                continue;
            }
            destination[index] = converter(source[sourceIndex++]);
        }
    }

    private static void ConvertRequired<TSource, TDestination>(
        ReadOnlySpan<TSource> source,
        Span<TDestination> destination,
        Func<TSource, TDestination> converter)
    {
        CheckDestinationLength(destination.Length, source.Length, "Destination is shorter than the source.");
        for (var index = 0; index < source.Length; ++index) destination[index] = converter(source[index]);
    }

    private static void CheckDestinationLength(int destinationLength, int requiredLength, string message)
    {
        if (destinationLength < requiredLength) throw new ArgumentException(message);
    }

    private static readonly int EpochDayNumber = new DateOnly(1970, 1, 1).DayNumber;
}
