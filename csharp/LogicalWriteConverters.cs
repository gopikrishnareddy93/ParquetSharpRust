using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using TextEncoding = System.Text.Encoding;

namespace ParquetSharpRust;

public static unsafe class LogicalWrite
{
    public const long DateTimeOffset = 621355968000000000;

    public static void ConvertByteArray(ReadOnlySpan<byte[]?> source, Span<short> defLevels, Span<ByteArray> destination, short nullLevel, ByteBuffer byteBuffer)
    {
        if (defLevels.IsEmpty)
        {
            ValidateRequiredBuffers(source.Length, destination.Length);
            ValidateBuffer(byteBuffer);
            for (var index = 0; index < source.Length; ++index)
            {
                var value = source[index];
                if (value == null) throw new ArgumentException("Null supplied for a required column.");
                var target = byteBuffer.Allocate(value.Length);
                CopyToPointer(value, target.Pointer);
                destination[index] = target;
            }
            return;
        }
        ValidateNullableBuffers(source.Length, defLevels.Length);
        var valueCount = 0;
        foreach (var value in source) if (value != null) ++valueCount;
        ValidateRequiredBuffers(valueCount, destination.Length);
        ValidateBuffer(byteBuffer);
        var destinationIndex = 0;
        for (var index = 0; index < source.Length; ++index)
        {
            var value = source[index];
            defLevels[index] = value == null ? nullLevel : checked((short)(nullLevel + 1));
            if (value == null) continue;
            var target = byteBuffer.Allocate(value.Length);
            CopyToPointer(value, target.Pointer);
            destination[destinationIndex++] = target;
        }
    }

    public static void ConvertDateOnly(ReadOnlySpan<DateOnly> source, Span<int> destination) =>
        ConvertRequired(source, destination, FromDateOnly);

    public static void ConvertDateOnly(ReadOnlySpan<DateOnly?> source, Span<short> defLevels, Span<int> destination, short nullLevel) =>
        ConvertNullable(source, defLevels, destination, nullLevel, FromDateOnly);

    public static void ConvertDateTimeMicros(ReadOnlySpan<DateTime> source, Span<long> destination) =>
        ConvertRequired(source, destination, FromDateTimeMicros);

    public static void ConvertDateTimeMicros(ReadOnlySpan<DateTime?> source, Span<short> defLevels, Span<long> destination, short nullLevel) =>
        ConvertNullable(source, defLevels, destination, nullLevel, FromDateTimeMicros);

    public static void ConvertDateTimeMillis(ReadOnlySpan<DateTime> source, Span<long> destination) =>
        ConvertRequired(source, destination, FromDateTimeMillis);

    public static void ConvertDateTimeMillis(ReadOnlySpan<DateTime?> source, Span<short> defLevels, Span<long> destination, short nullLevel) =>
        ConvertNullable(source, defLevels, destination, nullLevel, FromDateTimeMillis);

    public static void ConvertDecimal128(ReadOnlySpan<decimal> source, Span<FixedLenByteArray> destination, decimal multiplier, ByteBuffer byteBuffer) =>
        ConvertDecimalFixed(source, destination, multiplier, byteBuffer, 16);

    public static void ConvertDecimal128(ReadOnlySpan<decimal?> source, Span<short> defLevels, Span<FixedLenByteArray> destination, decimal multiplier, short nullLevel, ByteBuffer byteBuffer) =>
        ConvertNullableFixed(source, defLevels, destination, nullLevel, value => FromDecimal(value, multiplier, byteBuffer, 16));

    public static void ConvertDecimal(ReadOnlySpan<decimal> source, Span<FixedLenByteArray> destination, decimal multiplier, ByteBuffer byteBuffer, int typeLength) =>
        ConvertDecimalFixed(source, destination, multiplier, byteBuffer, typeLength);

    public static void ConvertDecimal(ReadOnlySpan<decimal> source, Span<int> destination, decimal multiplier) =>
        ConvertRequired(source, destination, value => checked((int)decimal.Truncate(value * multiplier)));

    public static void ConvertDecimal(ReadOnlySpan<decimal> source, Span<long> destination, decimal multiplier) =>
        ConvertRequired(source, destination, value => checked((long)decimal.Truncate(value * multiplier)));

    public static void ConvertDecimal(ReadOnlySpan<decimal?> source, Span<short> defLevels, Span<FixedLenByteArray> destination, decimal multiplier, short nullLevel, ByteBuffer byteBuffer, int typeLength) =>
        ConvertNullableFixed(source, defLevels, destination, nullLevel, value => FromDecimal(value, multiplier, byteBuffer, typeLength));

    public static void ConvertDecimal(ReadOnlySpan<decimal?> source, Span<short> defLevels, Span<int> destination, decimal multiplier, short nullLevel) =>
        ConvertNullable(source, defLevels, destination, nullLevel, value => checked((int)decimal.Truncate(value * multiplier)));

    public static void ConvertDecimal(ReadOnlySpan<decimal?> source, Span<short> defLevels, Span<long> destination, decimal multiplier, short nullLevel) =>
        ConvertNullable(source, defLevels, destination, nullLevel, value => checked((long)decimal.Truncate(value * multiplier)));

    public static void ConvertHalf(ReadOnlySpan<Half> source, Span<FixedLenByteArray> destination, ByteBuffer byteBuffer) =>
        ConvertRequired(source, destination, value => FromHalf(value, byteBuffer));

    public static void ConvertHalf(ReadOnlySpan<Half?> source, Span<short> defLevels, Span<FixedLenByteArray> destination, short nullLevel, ByteBuffer byteBuffer) =>
        ConvertNullableFixed(source, defLevels, destination, nullLevel, value => FromHalf(value, byteBuffer));

    public static void ConvertInt16(ReadOnlySpan<short> source, Span<int> destination) =>
        ConvertRequired(source, destination, static value => value);

    public static void ConvertInt16(ReadOnlySpan<short?> source, Span<short> defLevels, Span<int> destination, short nullLevel) =>
        ConvertNullable(source, defLevels, destination, nullLevel, static value => value);

    public static void ConvertInt8(ReadOnlySpan<sbyte?> source, Span<short> defLevels, Span<int> destination, short nullLevel) =>
        ConvertNullable(source, defLevels, destination, nullLevel, static value => value);

    public static void ConvertInt8(ReadOnlySpan<sbyte> source, Span<int> destination) =>
        ConvertRequired(source, destination, static value => value);

    public static void ConvertNative<TValue>(ReadOnlySpan<TValue> source, Span<TValue> destination) =>
        source.CopyTo(destination);

    public static void ConvertNative<TValue>(ReadOnlySpan<TValue?> source, Span<short> defLevels, Span<TValue> destination, short nullLevel) where TValue : struct =>
        ConvertNullable(source, defLevels, destination, nullLevel, static value => value);

    public static void ConvertString(ReadOnlySpan<string?> source, Span<short> defLevels, Span<ByteArray> destination, short nullLevel, ByteBuffer byteBuffer)
    {
        if (defLevels.IsEmpty)
        {
            ValidateRequiredBuffers(source.Length, destination.Length);
            ValidateBuffer(byteBuffer);
            for (var index = 0; index < source.Length; ++index)
            {
                var value = source[index];
                if (value == null) throw new ArgumentException("Null supplied for a required column.");
                var byteCount = TextEncoding.UTF8.GetByteCount(value);
                var target = byteBuffer.Allocate(byteCount);
                TextEncoding.UTF8.GetBytes(value.AsSpan(), new Span<byte>((void*)target.Pointer, byteCount));
                destination[index] = target;
            }
            return;
        }
        ValidateNullableBuffers(source.Length, defLevels.Length);
        var valueCount = 0;
        foreach (var value in source) if (value != null) ++valueCount;
        ValidateRequiredBuffers(valueCount, destination.Length);
        ValidateBuffer(byteBuffer);
        var destinationIndex = 0;
        for (var index = 0; index < source.Length; ++index)
        {
            var value = source[index];
            defLevels[index] = value == null ? nullLevel : checked((short)(nullLevel + 1));
            if (value == null) continue;
            var byteCount = TextEncoding.UTF8.GetByteCount(value);
            var target = byteBuffer.Allocate(byteCount);
            TextEncoding.UTF8.GetBytes(value.AsSpan(), new Span<byte>((void*)target.Pointer, byteCount));
            destination[destinationIndex++] = target;
        }
    }

    public static void ConvertTimeOnlyMicros(ReadOnlySpan<TimeOnly?> source, Span<short> defLevels, Span<long> destination, short nullLevel) =>
        ConvertNullable(source, defLevels, destination, nullLevel, FromTimeOnlyMicros);

    public static void ConvertTimeOnlyMicros(ReadOnlySpan<TimeOnly> source, Span<long> destination) =>
        ConvertRequired(source, destination, FromTimeOnlyMicros);

    public static void ConvertTimeOnlyMillis(ReadOnlySpan<TimeOnly?> source, Span<short> defLevels, Span<int> destination, short nullLevel) =>
        ConvertNullable(source, defLevels, destination, nullLevel, FromTimeOnlyMillis);

    public static void ConvertTimeOnlyMillis(ReadOnlySpan<TimeOnly> source, Span<int> destination) =>
        ConvertRequired(source, destination, FromTimeOnlyMillis);

    public static void ConvertTimeSpanMicros(ReadOnlySpan<TimeSpan?> source, Span<short> defLevels, Span<long> destination, short nullLevel) =>
        ConvertNullable(source, defLevels, destination, nullLevel, FromTimeSpanMicros);

    public static void ConvertTimeSpanMicros(ReadOnlySpan<TimeSpan> source, Span<long> destination) =>
        ConvertRequired(source, destination, FromTimeSpanMicros);

    public static void ConvertTimeSpanMillis(ReadOnlySpan<TimeSpan?> source, Span<short> defLevels, Span<int> destination, short nullLevel) =>
        ConvertNullable(source, defLevels, destination, nullLevel, FromTimeSpanMillis);

    public static void ConvertTimeSpanMillis(ReadOnlySpan<TimeSpan> source, Span<int> destination) =>
        ConvertRequired(source, destination, FromTimeSpanMillis);

    public static void ConvertUInt16(ReadOnlySpan<ushort?> source, Span<short> defLevels, Span<int> destination, short nullLevel) =>
        ConvertNullable(source, defLevels, destination, nullLevel, static value => value);

    public static void ConvertUInt16(ReadOnlySpan<ushort> source, Span<int> destination) =>
        ConvertRequired(source, destination, static value => value);

    public static void ConvertUInt8(ReadOnlySpan<byte> source, Span<int> destination) =>
        ConvertRequired(source, destination, static value => value);

    public static void ConvertUInt8(ReadOnlySpan<byte?> source, Span<short> defLevels, Span<int> destination, short nullLevel) =>
        ConvertNullable(source, defLevels, destination, nullLevel, static value => value);

    public static void ConvertUuid(ReadOnlySpan<Guid> source, Span<FixedLenByteArray> destination, ByteBuffer byteBuffer) =>
        ConvertRequired(source, destination, value => FromUuid(value, byteBuffer));

    public static void ConvertUuid(ReadOnlySpan<Guid?> source, Span<short> defLevels, Span<FixedLenByteArray> destination, short nullLevel, ByteBuffer byteBuffer) =>
        ConvertNullableFixed(source, defLevels, destination, nullLevel, value => FromUuid(value, byteBuffer));

    public static ByteArray FromByteArray(byte[] array, ByteBuffer byteBuffer)
    {
        if (array == null) throw new ArgumentNullException(nameof(array));
        ValidateBuffer(byteBuffer);
        var result = byteBuffer.Allocate(array.Length);
        CopyToPointer(array, result.Pointer);
        return result;
    }

    public static int FromDateOnly(DateOnly source) => source.DayNumber - EpochDayNumber;

    public static long FromDateTimeMicros(DateTime source) => (source.Ticks - DateTimeOffset) / 10;

    public static long FromDateTimeMillis(DateTime source) => (source.Ticks - DateTimeOffset) / TimeSpan.TicksPerMillisecond;

    public static FixedLenByteArray FromDecimal(decimal source, decimal multiplier, ByteBuffer byteBuffer) =>
        FromDecimal(source, multiplier, byteBuffer, 16);

    public static FixedLenByteArray FromFixedLength<TValue>(in TValue value, ByteBuffer byteBuffer) where TValue : unmanaged
    {
        ValidateBuffer(byteBuffer);
        var size = Unsafe.SizeOf<TValue>();
        var result = byteBuffer.Allocate(size);
        Unsafe.WriteUnaligned((void*)result.Pointer, value);
        return new FixedLenByteArray(result.Pointer);
    }

    public static ByteArray FromString(string str, ByteBuffer byteBuffer)
    {
        if (str == null) throw new ArgumentNullException(nameof(str));
        ValidateBuffer(byteBuffer);
        var length = TextEncoding.UTF8.GetByteCount(str);
        var result = byteBuffer.Allocate(length);
        TextEncoding.UTF8.GetBytes(str.AsSpan(), new Span<byte>((void*)result.Pointer, length));
        return result;
    }

    public static long FromTimeOnlyMicros(TimeOnly source) => source.Ticks / 10;

    public static int FromTimeOnlyMillis(TimeOnly source) => checked((int)(source.Ticks / TimeSpan.TicksPerMillisecond));

    public static long FromTimeSpanMicros(TimeSpan source) => source.Ticks / 10;

    public static int FromTimeSpanMillis(TimeSpan source) => unchecked((int)(source.Ticks / TimeSpan.TicksPerMillisecond));

    public static FixedLenByteArray FromUuid(Guid uuid, ByteBuffer byteBuffer)
    {
        ValidateBuffer(byteBuffer);
        var result = byteBuffer.Allocate(16);
        if (!uuid.TryWriteBytes(new Span<byte>((void*)result.Pointer, 16), bigEndian: true, out _))
            throw new InvalidOperationException("UUID buffer must hold 16 bytes.");
        return new FixedLenByteArray(result.Pointer);
    }

    public static Delegate GetNativeConverter<TTLogical, TTPhysical>() =>
        (Func<TTLogical, TTPhysical>)ConvertNativeValue<TTLogical, TTPhysical>;

    public static Delegate GetNullableNativeConverter<TTLogical, TTPhysical>()
        where TTLogical : struct
        where TTPhysical : struct =>
        (Func<TTLogical?, TTPhysical?>)ConvertNullableNativeValue<TTLogical, TTPhysical>;

    internal static TPhysical ConvertValue<TLogical, TPhysical>(TLogical value, ColumnDescriptor descriptor, ByteBuffer byteBuffer)
    {
        if (typeof(TLogical) == typeof(DateTimeNanos) && typeof(TPhysical) == typeof(long))
        {
            var ticks = Unsafe.As<TLogical, DateTimeNanos>(ref value).Ticks;
            return Unsafe.As<long, TPhysical>(ref ticks);
        }
        if (typeof(TLogical) == typeof(DateTimeNanos?) && typeof(TPhysical) == typeof(long))
        {
            var ticks = Unsafe.As<TLogical, DateTimeNanos?>(ref value)!.Value.Ticks;
            return Unsafe.As<long, TPhysical>(ref ticks);
        }
        if (typeof(TLogical) == typeof(TimeSpanNanos) && typeof(TPhysical) == typeof(long))
        {
            var ticks = Unsafe.As<TLogical, TimeSpanNanos>(ref value).Ticks;
            return Unsafe.As<long, TPhysical>(ref ticks);
        }
        if (typeof(TLogical) == typeof(TimeSpanNanos?) && typeof(TPhysical) == typeof(long))
        {
            var ticks = Unsafe.As<TLogical, TimeSpanNanos?>(ref value)!.Value.Ticks;
            return Unsafe.As<long, TPhysical>(ref ticks);
        }
        if (typeof(TLogical) == typeof(Date) && typeof(TPhysical) == typeof(int))
        {
            var days = Unsafe.As<TLogical, Date>(ref value).Days;
            return Unsafe.As<int, TPhysical>(ref days);
        }
        if (typeof(TLogical) == typeof(Date?) && typeof(TPhysical) == typeof(int))
        {
            var days = Unsafe.As<TLogical, Date?>(ref value)!.Value.Days;
            return Unsafe.As<int, TPhysical>(ref days);
        }
        if (typeof(TLogical) == typeof(DateOnly) && typeof(TPhysical) == typeof(int))
        {
            var days = FromDateOnly(Unsafe.As<TLogical, DateOnly>(ref value));
            return Unsafe.As<int, TPhysical>(ref days);
        }
        if (typeof(TLogical) == typeof(DateOnly?) && typeof(TPhysical) == typeof(int))
        {
            var days = FromDateOnly(Unsafe.As<TLogical, DateOnly?>(ref value)!.Value);
            return Unsafe.As<int, TPhysical>(ref days);
        }
        if ((typeof(TLogical) == typeof(DateTime) || typeof(TLogical) == typeof(DateTime?)) && typeof(TPhysical) == typeof(int) && descriptor.Logical == 7)
        {
            var dt = typeof(TLogical) == typeof(DateTime)
                ? Unsafe.As<TLogical, DateTime>(ref value)
                : Unsafe.As<TLogical, DateTime?>(ref value)!.Value;
            var days = new Date(dt).Days;
            return Unsafe.As<int, TPhysical>(ref days);
        }
        if ((typeof(TLogical) == typeof(DateTime) || typeof(TLogical) == typeof(DateTime?)) && typeof(TPhysical) == typeof(long))
        {
            var dt = typeof(TLogical) == typeof(DateTime)
                ? Unsafe.As<TLogical, DateTime>(ref value)
                : Unsafe.As<TLogical, DateTime?>(ref value)!.Value;
            var encoded = descriptor.Unit == TimeUnit.Millis ? FromDateTimeMillis(dt) : FromDateTimeMicros(dt);
            return Unsafe.As<long, TPhysical>(ref encoded);
        }
        if ((typeof(TLogical) == typeof(TimeOnly) || typeof(TLogical) == typeof(TimeOnly?)) &&
            typeof(TPhysical) == (descriptor.Unit == TimeUnit.Millis ? typeof(int) : typeof(long)))
        {
            var to = typeof(TLogical) == typeof(TimeOnly)
                ? Unsafe.As<TLogical, TimeOnly>(ref value)
                : Unsafe.As<TLogical, TimeOnly?>(ref value)!.Value;
            if (typeof(TPhysical) == typeof(int))
            {
                var millis = FromTimeOnlyMillis(to);
                return Unsafe.As<int, TPhysical>(ref millis);
            }
            var micros = FromTimeOnlyMicros(to);
            return Unsafe.As<long, TPhysical>(ref micros);
        }
        if ((typeof(TLogical) == typeof(TimeSpan) || typeof(TLogical) == typeof(TimeSpan?)) &&
            typeof(TPhysical) == (descriptor.Unit == TimeUnit.Millis ? typeof(int) : typeof(long)))
        {
            var ts = typeof(TLogical) == typeof(TimeSpan)
                ? Unsafe.As<TLogical, TimeSpan>(ref value)
                : Unsafe.As<TLogical, TimeSpan?>(ref value)!.Value;
            if (typeof(TPhysical) == typeof(int))
            {
                var millis = FromTimeSpanMillis(ts);
                return Unsafe.As<int, TPhysical>(ref millis);
            }
            var micros = FromTimeSpanMicros(ts);
            return Unsafe.As<long, TPhysical>(ref micros);
        }
        if ((typeof(TLogical) == typeof(decimal) || typeof(TLogical) == typeof(decimal?)) &&
            (typeof(TPhysical) == typeof(int) || typeof(TPhysical) == typeof(long) || typeof(TPhysical) == typeof(FixedLenByteArray)))
        {
            var number = typeof(TLogical) == typeof(decimal)
                ? Unsafe.As<TLogical, decimal>(ref value)
                : Unsafe.As<TLogical, decimal?>(ref value)!.Value;
            var multiplier = DecimalMultiplier(descriptor.TypeScale);
            if (typeof(TPhysical) == typeof(int))
            {
                var i32 = checked((int)decimal.Truncate(number * multiplier));
                return Unsafe.As<int, TPhysical>(ref i32);
            }
            if (typeof(TPhysical) == typeof(long))
            {
                var i64 = checked((long)decimal.Truncate(number * multiplier));
                return Unsafe.As<long, TPhysical>(ref i64);
            }
            var fba = FromDecimal(number, multiplier, byteBuffer, descriptor.TypeLength);
            return Unsafe.As<FixedLenByteArray, TPhysical>(ref fba);
        }
        if ((typeof(TLogical) == typeof(Guid) || typeof(TLogical) == typeof(Guid?)) && typeof(TPhysical) == typeof(FixedLenByteArray))
        {
            var guid = typeof(TLogical) == typeof(Guid)
                ? Unsafe.As<TLogical, Guid>(ref value)
                : Unsafe.As<TLogical, Guid?>(ref value)!.Value;
            var fba = FromUuid(guid, byteBuffer);
            return Unsafe.As<FixedLenByteArray, TPhysical>(ref fba);
        }
        if ((typeof(TLogical) == typeof(Half) || typeof(TLogical) == typeof(Half?)) && typeof(TPhysical) == typeof(FixedLenByteArray))
        {
            var half = typeof(TLogical) == typeof(Half)
                ? Unsafe.As<TLogical, Half>(ref value)
                : Unsafe.As<TLogical, Half?>(ref value)!.Value;
            var fba = FromHalf(half, byteBuffer);
            return Unsafe.As<FixedLenByteArray, TPhysical>(ref fba);
        }
        if (typeof(TLogical) == typeof(string) && typeof(TPhysical) == typeof(ByteArray))
        {
            var ba = FromString(Unsafe.As<TLogical, string>(ref value), byteBuffer);
            return Unsafe.As<ByteArray, TPhysical>(ref ba);
        }
        if (typeof(TLogical) == typeof(byte[]) && typeof(TPhysical) == typeof(ByteArray))
        {
            var ba = FromByteArray(Unsafe.As<TLogical, byte[]>(ref value), byteBuffer);
            return Unsafe.As<ByteArray, TPhysical>(ref ba);
        }
        if (typeof(TLogical) == typeof(byte[]) && typeof(TPhysical) == typeof(FixedLenByteArray))
        {
            var allocated = FromByteArray(Unsafe.As<TLogical, byte[]>(ref value), byteBuffer);
            var fba = new FixedLenByteArray(allocated.Pointer);
            return Unsafe.As<FixedLenByteArray, TPhysical>(ref fba);
        }
        if ((typeof(TLogical) == typeof(uint) || typeof(TLogical) == typeof(uint?)) && typeof(TPhysical) == typeof(int))
        {
            var u32 = typeof(TLogical) == typeof(uint)
                ? Unsafe.As<TLogical, uint>(ref value)
                : Unsafe.As<TLogical, uint?>(ref value)!.Value;
            var i32 = unchecked((int)u32);
            return Unsafe.As<int, TPhysical>(ref i32);
        }
        if ((typeof(TLogical) == typeof(ulong) || typeof(TLogical) == typeof(ulong?)) && typeof(TPhysical) == typeof(long))
        {
            var u64 = typeof(TLogical) == typeof(ulong)
                ? Unsafe.As<TLogical, ulong>(ref value)
                : Unsafe.As<TLogical, ulong?>(ref value)!.Value;
            var i64 = unchecked((long)u64);
            return Unsafe.As<long, TPhysical>(ref i64);
        }
        if (typeof(TLogical) == typeof(TPhysical))
            return Unsafe.As<TLogical, TPhysical>(ref value);

        return ConvertValueSlow<TLogical, TPhysical>(value!, descriptor, byteBuffer);
    }

    private static TPhysical ConvertValueSlow<TLogical, TPhysical>(object value, ColumnDescriptor descriptor, ByteBuffer byteBuffer)
    {
        var logicalType = Nullable.GetUnderlyingType(typeof(TLogical)) ?? typeof(TLogical);
        object converted;
        if (logicalType == typeof(sbyte) || logicalType == typeof(byte) ||
            logicalType == typeof(short) || logicalType == typeof(ushort))
            converted = System.Convert.ChangeType(value, typeof(TPhysical), System.Globalization.CultureInfo.InvariantCulture);
        else if (value is TPhysical physical)
            return physical;
        else
            throw new NotSupportedException($"No logical write conversion is defined from {logicalType} to {typeof(TPhysical)}.");
        return (TPhysical)converted;
    }

    private static FixedLenByteArray FromDecimal(decimal source, decimal multiplier, ByteBuffer byteBuffer, int typeLength)
    {
        if (typeLength <= 0) throw new ArgumentOutOfRangeException(nameof(typeLength));
        ValidateBuffer(byteBuffer);
        Span<byte> temp = typeLength <= 64 ? stackalloc byte[typeLength] : new byte[typeLength];
        DecimalConverter.WriteBigEndian(temp, source, multiplier);
        var result = byteBuffer.Allocate(typeLength);
        temp.CopyTo(new Span<byte>((void*)result.Pointer, typeLength));
        return new FixedLenByteArray(result.Pointer);
    }

    private static void ConvertDecimalFixed(ReadOnlySpan<decimal> source, Span<FixedLenByteArray> destination, decimal multiplier, ByteBuffer byteBuffer, int typeLength)
    {
        ValidateRequiredBuffers(source.Length, destination.Length);
        if (typeLength <= 0) throw new ArgumentOutOfRangeException(nameof(typeLength));
        ValidateBuffer(byteBuffer);
        if (source.IsEmpty) return;
        var block = byteBuffer.Allocate(checked(source.Length * typeLength));
        var blockSpan = new Span<byte>((void*)block.Pointer, source.Length * typeLength);
        for (var index = 0; index < source.Length; ++index)
        {
            var offset = index * typeLength;
            DecimalConverter.WriteBigEndian(blockSpan.Slice(offset, typeLength), source[index], multiplier);
            destination[index] = new FixedLenByteArray(IntPtr.Add(block.Pointer, offset));
        }
    }

    private static void ConvertNullableFixed<TSource>(
        ReadOnlySpan<TSource?> source, Span<short> defLevels, Span<FixedLenByteArray> destination,
        short nullLevel, Func<TSource, FixedLenByteArray> converter) where TSource : struct
    {
        ValidateNullableBuffers(source.Length, defLevels.Length);
        ValidateRequiredBuffers(CountPresent(source), destination.Length);
        var destinationIndex = 0;
        for (var index = 0; index < source.Length; ++index)
        {
            if (source[index] is not TSource value)
            {
                defLevels[index] = nullLevel;
                continue;
            }
            defLevels[index] = checked((short)(nullLevel + 1));
            destination[destinationIndex++] = converter(value);
        }
    }

    private static void ConvertNullable<TSource, TDestination>(
        ReadOnlySpan<TSource?> source, Span<short> defLevels, Span<TDestination> destination,
        short nullLevel, Func<TSource, TDestination> converter) where TSource : struct
    {
        ValidateNullableBuffers(source.Length, defLevels.Length);
        ValidateRequiredBuffers(CountPresent(source), destination.Length);
        var destinationIndex = 0;
        for (var index = 0; index < source.Length; ++index)
        {
            if (source[index] is not TSource value)
            {
                defLevels[index] = nullLevel;
                continue;
            }
            defLevels[index] = checked((short)(nullLevel + 1));
            destination[destinationIndex++] = converter(value);
        }
    }

    private static void ConvertRequired<TSource, TDestination>(
        ReadOnlySpan<TSource> source, Span<TDestination> destination, Func<TSource, TDestination> converter)
    {
        ValidateRequiredBuffers(source.Length, destination.Length);
        for (var index = 0; index < source.Length; ++index) destination[index] = converter(source[index]);
    }

    private static void ConvertRequired<TValue>(ReadOnlySpan<TValue> source, Span<TValue> destination)
    {
        ValidateRequiredBuffers(source.Length, destination.Length);
        source.CopyTo(destination);
    }

    private static FixedLenByteArray FromHalf(Half value, ByteBuffer byteBuffer)
    {
        ValidateBuffer(byteBuffer);
        var result = byteBuffer.Allocate(sizeof(ushort));
        BinaryPrimitives.WriteUInt16LittleEndian(new Span<byte>((void*)result.Pointer, sizeof(ushort)), BitConverter.HalfToUInt16Bits(value));
        return new FixedLenByteArray(result.Pointer);
    }

    private static TTPhysical ConvertNativeValue<TTLogical, TTPhysical>(TTLogical value)
    {
        if (value is TTPhysical converted) return converted;
        if (value is DateTimeNanos timestamp && typeof(TTPhysical) == typeof(long))
            return (TTPhysical)(object)timestamp.Ticks;
        if (value is TimeSpanNanos time && typeof(TTPhysical) == typeof(long))
            return (TTPhysical)(object)time.Ticks;
        if (value == null) return default!;
        return (TTPhysical)System.Convert.ChangeType(value, typeof(TTPhysical), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static TTPhysical? ConvertNullableNativeValue<TTLogical, TTPhysical>(TTLogical? value)
        where TTLogical : struct
        where TTPhysical : struct =>
        value.HasValue ? ConvertNativeValue<TTLogical, TTPhysical>(value.Value) : null;

    internal static decimal DecimalMultiplier(int scale)
    {
        if (scale < 0 || scale > 28) throw new ArgumentOutOfRangeException(nameof(scale));
        var multiplier = 1m;
        for (var index = 0; index < scale; ++index) multiplier *= 10m;
        return multiplier;
    }

    private static void ValidateBuffer(ByteBuffer byteBuffer)
    {
        if (byteBuffer == null) throw new ArgumentNullException(nameof(byteBuffer));
    }

    private static int CountPresent<TSource>(ReadOnlySpan<TSource?> source) where TSource : struct
    {
        var count = 0;
        foreach (var value in source) if (value.HasValue) ++count;
        return count;
    }

    private static void ValidateNullableBuffers(int sourceLength, int defLevelsLength)
    {
        if (defLevelsLength < sourceLength) throw new ArgumentException("Definition-level destination is shorter than the source.");
    }

    private static void ValidateRequiredBuffers(int sourceLength, int destinationLength)
    {
        if (destinationLength < sourceLength) throw new ArgumentException("Destination is shorter than the source.");
    }

    private static unsafe void CopyToPointer(ReadOnlySpan<byte> source, IntPtr pointer)
    {
        if (source.IsEmpty) return;
        source.CopyTo(new Span<byte>((void*)pointer, source.Length));
    }

    private static readonly int EpochDayNumber = new DateOnly(1970, 1, 1).DayNumber;
}
