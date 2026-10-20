using System;

namespace ParquetSharpRust;

public readonly struct TimeSpanNanos : IEquatable<TimeSpanNanos>
{
    public TimeSpanNanos(long ticks)
    {
        Ticks = ticks;
    }

    public TimeSpanNanos(TimeSpan timeSpan)
        : this(checked(timeSpan.Ticks * 100))
    {
    }

    public readonly long Ticks;
    public TimeSpan TimeSpan => TimeSpan.FromTicks(Ticks / 100);
    public bool Equals(TimeSpanNanos other) => Ticks == other.Ticks;
    public override bool Equals(object? obj) => obj is TimeSpanNanos other && Equals(other);
    public override int GetHashCode() => Ticks.GetHashCode();
    public override string ToString() => TimeSpan.ToString();
}
