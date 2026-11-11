using System;
using System.Globalization;

namespace ParquetSharpRust;

public readonly struct DateTimeNanos : IComparable<DateTimeNanos>, IComparable, IEquatable<DateTimeNanos>
{
    public DateTimeNanos(DateTime dateTime)
        : this(checked((dateTime.Ticks - DateTimeOffset) * 100))
    {
    }

    public DateTimeNanos(long ticks)
    {
        Ticks = ticks;
    }

    public readonly long Ticks;
    public DateTime DateTime => new DateTime(checked(DateTimeOffset + Ticks / 100), DateTimeKind.Unspecified);
    public int CompareTo(DateTimeNanos other) => Ticks.CompareTo(other.Ticks);
    public int CompareTo(object? obj) => obj is DateTimeNanos other ? CompareTo(other) : obj == null ? 1 : throw new ArgumentException("Object must be a DateTimeNanos.", nameof(obj));
    public bool Equals(DateTimeNanos other) => Ticks == other.Ticks;
    public override bool Equals(object? obj) => obj is DateTimeNanos other && Equals(other);
    public override int GetHashCode() => Ticks.GetHashCode();
    public override string ToString() => DateTime.ToString(CultureInfo.CurrentCulture);
    public string ToString(string? format, IFormatProvider? formatProvider = null) => DateTime.ToString(format, formatProvider);
    public static DateTimeNanos FromDotnetTicks(long dotnetTicks) => new DateTimeNanos(checked((dotnetTicks - DateTimeOffset) * 100));
    public static readonly DateTime MaxDateTimeValue = new DateTime(checked(DateTimeOffset + long.MaxValue / 100), DateTimeKind.Unspecified);
    public static readonly DateTime MinDateTimeValue = new DateTime(checked(DateTimeOffset + long.MinValue / 100), DateTimeKind.Unspecified);
    public static bool operator ==(DateTimeNanos left, DateTimeNanos right) => left.Equals(right);
    public static bool operator !=(DateTimeNanos left, DateTimeNanos right) => !left.Equals(right);
    public static bool operator <(DateTimeNanos left, DateTimeNanos right) => left.Ticks < right.Ticks;
    public static bool operator >(DateTimeNanos left, DateTimeNanos right) => left.Ticks > right.Ticks;
    public static bool operator <=(DateTimeNanos left, DateTimeNanos right) => left.Ticks <= right.Ticks;
    public static bool operator >=(DateTimeNanos left, DateTimeNanos right) => left.Ticks >= right.Ticks;
    private const long DateTimeOffset = 621355968000000000;
}
