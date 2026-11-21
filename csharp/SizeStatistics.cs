using System;
using System.Text.Json;

namespace ParquetSharpRust;

public sealed class SizeStatistics
{
    internal SizeStatistics(
        long? unencodedByteArrayDataBytes,
        long[]? repetitionLevelHistogram,
        long[]? definitionLevelHistogram)
    {
        UnencodedByteArrayDataBytes = unencodedByteArrayDataBytes;
        RepetitionLevelHistogram = repetitionLevelHistogram ?? Array.Empty<long>();
        DefinitionLevelHistogram = definitionLevelHistogram ?? Array.Empty<long>();
    }

    public long? UnencodedByteArrayDataBytes { get; }

    public long[] RepetitionLevelHistogram { get; }

    public long[] DefinitionLevelHistogram { get; }

    public bool IsValid =>
        UnencodedByteArrayDataBytes.HasValue
        || RepetitionLevelHistogram.Length > 0
        || DefinitionLevelHistogram.Length > 0;

    internal static SizeStatistics FromJson(JsonElement element)
    {
        long? unencodedBytes = element.TryGetProperty("unencodedByteArrayDataBytes", out var bytesProp)
            && bytesProp.ValueKind == JsonValueKind.Number
            ? bytesProp.GetInt64()
            : null;

        return new SizeStatistics(
            unencodedBytes,
            ReadHistogram(element, "repetitionLevelHistogram"),
            ReadHistogram(element, "definitionLevelHistogram"));
    }

    private static long[] ReadHistogram(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<long>();
        }

        var length = prop.GetArrayLength();
        if (length == 0)
        {
            return Array.Empty<long>();
        }

        var result = new long[length];
        var index = 0;
        foreach (var item in prop.EnumerateArray())
        {
            result[index++] = item.GetInt64();
        }
        return result;
    }
}
