using System;

namespace ParquetSharpRust;

public readonly struct Date : IComparable<Date>, IComparable, IEquatable<Date>
{
    private static readonly DateTime Epoch = new DateTime(1970, 1, 1);

    public Date(DateTime dateTime)
    {
        Days = checked((int)(dateTime.Date - Epoch).TotalDays);
    }

    public Date(int days)
    {
        Days = days;
    }

    public Date(int year, int month, int day)
        : this(new DateTime(year, month, day))
    {
    }

    public readonly int Days;
    public DateTime DateTime => Epoch.AddDays(Days);
    public Date AddDays(int days) => new Date(checked(Days + days));
    public int CompareTo(Date other) => Days.CompareTo(other.Days);
    public int CompareTo(object? obj) => obj is Date other ? CompareTo(other) : obj == null ? 1 : throw new ArgumentException("Object must be a Date.", nameof(obj));
    public bool Equals(Date other) => Days == other.Days;
    public override bool Equals(object? obj) => obj is Date other && Equals(other);
    public override int GetHashCode() => Days;
    public override string ToString() => DateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    public static bool operator ==(Date left, Date right) => left.Equals(right);
    public static bool operator !=(Date left, Date right) => !left.Equals(right);
    public static bool operator <(Date left, Date right) => left.Days < right.Days;
    public static bool operator >(Date left, Date right) => left.Days > right.Days;
    public static bool operator <=(Date left, Date right) => left.Days <= right.Days;
    public static bool operator >=(Date left, Date right) => left.Days >= right.Days;
}
