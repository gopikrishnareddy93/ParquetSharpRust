using System;
using System.Collections.Generic;

namespace ParquetSharpRust;

public sealed class ByteArrayReaderCache<TPhysical, TLogical> where TPhysical : notnull
{
    public ByteArrayReaderCache(ColumnChunkMetaData columnChunkMetaData)
    {
        if (columnChunkMetaData == null) throw new ArgumentNullException(nameof(columnChunkMetaData));
    }

    public bool IsUsable => true;

    public TLogical Add(TPhysical physical, TLogical logical)
    {
        _values[physical] = logical;
        return logical;
    }

    public void Clear() => _values.Clear();

    public byte[] GetScratchBuffer(int minLength)
    {
        if (minLength < 0) throw new ArgumentOutOfRangeException(nameof(minLength));
        if (_scratchBuffer.Length < minLength) Array.Resize(ref _scratchBuffer, minLength);
        return _scratchBuffer;
    }

    public bool TryGetValue(TPhysical physical, out TLogical logical) =>
        _values.TryGetValue(physical, out logical!);

    private readonly Dictionary<TPhysical, TLogical> _values = new Dictionary<TPhysical, TLogical>();
    private byte[] _scratchBuffer = Array.Empty<byte>();
}
