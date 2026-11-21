using System;
using System.Collections.Generic;
using System.Text.Json;

namespace ParquetSharpRust;

public sealed class OffsetIndex : IDisposable
{
    internal OffsetIndex(JsonElement metadata)
    {
        _metadata = metadata.Clone();
    }

    public int NumPages => _metadata.GetProperty("pageLocations").GetArrayLength();

    public IReadOnlyList<PageLocation> PageLocations
    {
        get
        {
            var locations = _metadata.GetProperty("pageLocations");
            var result = new PageLocation[locations.GetArrayLength()];
            var index = 0;
            foreach (var location in locations.EnumerateArray())
            {
                result[index++] = new PageLocation(
                    location.GetProperty("offset").GetInt64(),
                    location.GetProperty("compressedPageSize").GetInt32(),
                    location.GetProperty("firstRowIndex").GetInt64());
            }
            return result;
        }
    }

    public IReadOnlyList<long>? UnencodedByteArrayDataBytes
    {
        get
        {
            if (!_metadata.TryGetProperty("unencodedByteArrayDataBytes", out var values) ||
                values.ValueKind == JsonValueKind.Null)
            {
                return null;
            }
            var result = new long[values.GetArrayLength()];
            var index = 0;
            foreach (var element in values.EnumerateArray())
            {
                result[index++] = element.GetInt64();
            }
            return result;
        }
    }

    public void Dispose() { }

    private readonly JsonElement _metadata;
}
