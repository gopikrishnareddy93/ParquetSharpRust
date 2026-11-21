using System;

namespace ParquetSharpRust;

public readonly struct PageLocation : IEquatable<PageLocation>
{
    public PageLocation(long offset, int compressedPageSize, long firstRowIndex)
    {
        Offset = offset;
        CompressedPageSize = compressedPageSize;
        FirstRowIndex = firstRowIndex;
    }

    public long Offset { get; }
    public int CompressedPageSize { get; }
    public long FirstRowIndex { get; }

    public bool Equals(PageLocation other) =>
        Offset == other.Offset &&
        CompressedPageSize == other.CompressedPageSize &&
        FirstRowIndex == other.FirstRowIndex;

    public override bool Equals(object? obj) => obj is PageLocation other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Offset, CompressedPageSize, FirstRowIndex);
    public static bool operator ==(PageLocation left, PageLocation right) => left.Equals(right);
    public static bool operator !=(PageLocation left, PageLocation right) => !left.Equals(right);
    public override string ToString() =>
        $"PageLocation(Offset={Offset}, CompressedPageSize={CompressedPageSize}, FirstRowIndex={FirstRowIndex})";
}
