using System;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Text;
using TextEncoding = System.Text.Encoding;

namespace ParquetSharpRust;

internal static class LogicalValueConverter
{
    internal static TElement Convert<TElement>(object? value, ColumnDescriptor descriptor) =>
        (TElement)Convert(value, descriptor, typeof(TElement))!;

    [UnconditionalSuppressMessage("Trimming", "IL2067:Target parameter argument does not satisfy 'DynamicallyAccessedMembersAttribute' in call to target method.",
        Justification = "Nested<T> is a public value type whose single-argument constructor is preserved when T is instantiated.")]
    internal static object? Convert(object? value, ColumnDescriptor descriptor, Type elementType)
    {
        if (elementType.IsGenericType && elementType.GetGenericTypeDefinition() == typeof(Nested<>))
            return Activator.CreateInstance(elementType,
                new[] { Convert(value, descriptor, elementType.GetGenericArguments()[0]) });
        if (value == null)
        {
            if (!elementType.IsValueType || Nullable.GetUnderlyingType(elementType) != null) return null;
            throw new ParquetException("A null Parquet value cannot be converted to a non-nullable type.");
        }

        var targetType = Nullable.GetUnderlyingType(elementType) ?? elementType;
        descriptor.ValidateTemporalType(targetType);
        object converted;
        if (targetType == typeof(DateTimeNanos) && value is long timestampNanos)
            converted = new DateTimeNanos(timestampNanos);
        else if (targetType == typeof(TimeSpanNanos) && value is long timeNanos)
            converted = new TimeSpanNanos(timeNanos);
        else if (targetType == typeof(string) && value is byte[] text)
            converted = TextEncoding.UTF8.GetString(text);
        else if (targetType == typeof(byte[]))
            converted = (byte[])value;
        else if (targetType == typeof(Half) && value is byte[] halfBytes)
        {
            if (halfBytes.Length != 2) throw new ParquetException("A Float16 value must contain exactly 2 bytes.");
            converted = BinaryPrimitives.ReadHalfLittleEndian(halfBytes);
        }
        else if (targetType == typeof(Guid) && value is byte[] uuid)
        {
            if (uuid.Length != 16) throw new ParquetException("A UUID value must contain exactly 16 bytes.");
            converted = new Guid(uuid, bigEndian: true);
        }
        else if (targetType == typeof(decimal) && value is byte[] decimalBytes)
            converted = DecimalConverter.ReadDecimal(decimalBytes, descriptor.TypeScale);
        else if (targetType == typeof(decimal) && value is int intDecimal)
            converted = DecimalConverter.ScaleDecimal(intDecimal, descriptor.TypeScale);
        else if (targetType == typeof(decimal) && value is long longDecimal)
            converted = DecimalConverter.ScaleDecimal(longDecimal, descriptor.TypeScale);
        else if (targetType == typeof(Date) && value is int rawDate)
            converted = new Date(rawDate);
        else if (targetType == typeof(DateOnly) && value is int days)
            converted = DateOnly.FromDayNumber(checked(days + EpochDayNumber));
        else if (targetType == typeof(DateTime) && value is int dateDays)
            converted = new Date(dateDays).DateTime;
        else if (targetType == typeof(DateTime) && value is long timestamp)
        {
            var ticks = checked(DateTime.UnixEpoch.Ticks + timestamp * TicksPerUnit(descriptor.Unit));
            converted = new DateTime(ticks, descriptor.Adjusted ? DateTimeKind.Utc : DateTimeKind.Unspecified);
        }
        else if (targetType == typeof(TimeSpan) && value is long duration)
            converted = TimeSpan.FromTicks(checked(duration * TicksPerUnit(descriptor.Unit)));
        else if (targetType == typeof(TimeSpan) && value is int millis)
            converted = TimeSpan.FromTicks(checked((long)millis * TimeSpan.TicksPerMillisecond));
        else if (targetType == typeof(TimeOnly) && value is long timeMicros)
            converted = new TimeOnly(checked(timeMicros * TicksPerUnit(descriptor.Unit)));
        else if (targetType == typeof(TimeOnly) && value is int timeMillis)
            converted = new TimeOnly(checked((long)timeMillis * TimeSpan.TicksPerMillisecond));
        else if (targetType == typeof(uint) && value is int uintValue)
            converted = unchecked((uint)uintValue);
        else if (targetType == typeof(ulong) && value is long ulongValue)
            converted = unchecked((ulong)ulongValue);
        else if (targetType == typeof(Int96) && value is Int96 int96Value)
            converted = int96Value;
        else
            converted = System.Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
        return converted;
    }

    private static decimal ReadDecimal(byte[] bytes, int scale)
    {
        var unscaled = new BigInteger(bytes, isUnsigned: false, isBigEndian: true);
        return ScaleDecimal((decimal)unscaled, scale);
    }

    private static decimal ScaleDecimal(decimal value, int scale)
    {
        for (var index = 0; index < scale; ++index) value /= 10;
        return value;
    }

    private static long TicksPerUnit(TimeUnit unit) => unit switch
    {
        TimeUnit.Millis => TimeSpan.TicksPerMillisecond,
        TimeUnit.Micros => 10,
        _ => throw new NotSupportedException($"Logical conversion of temporal unit {unit} is not supported.")
    };

    private static readonly int EpochDayNumber = new DateOnly(1970, 1, 1).DayNumber;
}
