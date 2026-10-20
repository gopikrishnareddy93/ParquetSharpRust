using System;
using System.Runtime.InteropServices;
using TextEncoding = System.Text.Encoding;

namespace ParquetSharpRust;

public readonly unsafe struct ByteArray : IEquatable<ByteArray>
{
    public ByteArray(IntPtr pointer, int length)
    {
        if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));
        if (pointer == IntPtr.Zero && length != 0) throw new ArgumentNullException(nameof(pointer));
        Pointer = pointer;
        Length = length;
    }

    public readonly int Length;
    public readonly IntPtr Pointer;

    public bool Equals(ByteArray other) => ToByteArray().AsSpan().SequenceEqual(other.ToByteArray());
    public override bool Equals(object? obj) => obj is ByteArray other && Equals(other);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var value in ToByteArray()) hash.Add(value);
        return hash.ToHashCode();
    }
    public override string ToString() => TextEncoding.UTF8.GetString(ToByteArray());

    internal byte[] ToByteArray()
    {
        if (Length == 0) return Array.Empty<byte>();
        var result = new byte[Length];
        Marshal.Copy(Pointer, result, 0, result.Length);
        return result;
    }
}

public readonly struct FixedLenByteArray : IEquatable<FixedLenByteArray>
{
    public FixedLenByteArray(IntPtr pointer)
    {
        if (pointer == IntPtr.Zero) throw new ArgumentNullException(nameof(pointer));
        Pointer = pointer;
    }

    public readonly IntPtr Pointer;
    public bool Equals(FixedLenByteArray other) => Pointer == other.Pointer;
    public override bool Equals(object? obj) => obj is FixedLenByteArray other && Equals(other);
    public override int GetHashCode() => Pointer.GetHashCode();
    public override string ToString() => Pointer.ToString();
}
