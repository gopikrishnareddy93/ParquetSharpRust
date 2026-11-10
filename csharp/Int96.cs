using System;
using System.Globalization;

namespace ParquetSharpRust;

public readonly struct Int96 : IEquatable<Int96>
{
    public Int96(int a, int b, int c)
    {
        A = a;
        B = b;
        C = c;
    }

    public readonly int A;
    public readonly int B;
    public readonly int C;
    public bool Equals(Int96 other) => A == other.A && B == other.B && C == other.C;
    public override bool Equals(object? obj) => obj is Int96 other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(A, B, C);
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{C:X8}{B:X8}{A:X8}");
}
