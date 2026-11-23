using System;
using System.Buffers.Binary;
using System.Text.Json;

namespace ParquetSharpRust;

public class Statistics : IDisposable
{
    internal Statistics(JsonElement metadata)
    {
        _metadata = metadata.Clone();
    }

    public long DistinctCount => _metadata.GetProperty("distinctCount").ValueKind == JsonValueKind.Null
        ? -1 : _metadata.GetProperty("distinctCount").GetInt64();
    public bool HasMinMax => _metadata.GetProperty("min").ValueKind != JsonValueKind.Null &&
        _metadata.GetProperty("max").ValueKind != JsonValueKind.Null;
    public bool HasNanCount => _metadata.TryGetProperty("nanCount", out var prop)
        && prop.ValueKind == JsonValueKind.Number;
    public bool IsMaxValueExact => _metadata.TryGetProperty("isMaxValueExact", out var prop)
        && prop.ValueKind == JsonValueKind.True;
    public bool IsMinValueExact => _metadata.TryGetProperty("isMinValueExact", out var prop)
        && prop.ValueKind == JsonValueKind.True;
    public virtual object MaxUntyped => Decode("max");
    public virtual object MinUntyped => Decode("min");
    public long? NanCount => _metadata.TryGetProperty("nanCount", out var prop)
        && prop.ValueKind == JsonValueKind.Number
        ? prop.GetInt64()
        : null;
    public long NullCount => _metadata.GetProperty("nullCount").ValueKind == JsonValueKind.Null
        ? -1 : _metadata.GetProperty("nullCount").GetInt64();
    public long NumValues => _metadata.GetProperty("numValues").GetInt64();
    public PhysicalType PhysicalType => ParsePhysicalType(_metadata.GetProperty("physicalType").GetString());

    internal static Statistics Create(JsonElement metadata) =>
        ParsePhysicalType(metadata.GetProperty("physicalType").GetString()) switch
        {
            PhysicalType.Boolean => new Statistics<bool>(metadata),
            PhysicalType.Int32 => new Statistics<int>(metadata),
            PhysicalType.Int64 => new Statistics<long>(metadata),
            PhysicalType.Int96 => new Statistics<Int96>(metadata),
            PhysicalType.Float => new Statistics<float>(metadata),
            PhysicalType.Double => new Statistics<double>(metadata),
            PhysicalType.ByteArray or PhysicalType.FixedLenByteArray => new Statistics<byte[]>(metadata),
            _ => new Statistics(metadata)
        };

    private static PhysicalType ParsePhysicalType(string? physicalType) => physicalType switch
    {
        "BOOLEAN" => PhysicalType.Boolean,
        "INT32" => PhysicalType.Int32,
        "INT64" => PhysicalType.Int64,
        "INT96" => PhysicalType.Int96,
        "FLOAT" => PhysicalType.Float,
        "DOUBLE" => PhysicalType.Double,
        "BYTE_ARRAY" => PhysicalType.ByteArray,
        "FIXED_LEN_BYTE_ARRAY" => PhysicalType.FixedLenByteArray,
        _ => throw new ParquetException("Reader returned an unsupported statistics type.")
    };

    public void Dispose() { }

    internal int GetEstimatedMetadataBytes()
    {
        var total = 0;
        if (_metadata.TryGetProperty("min", out var min) && min.ValueKind == JsonValueKind.Array)
            total += min.GetArrayLength();
        if (_metadata.TryGetProperty("max", out var max) && max.ValueKind == JsonValueKind.Array)
            total += max.GetArrayLength();
        if (NullCount >= 0) total += sizeof(long);
        if (DistinctCount >= 0) total += sizeof(long);
        if (HasNanCount) total += sizeof(long);
        if (_metadata.TryGetProperty("isMinValueExact", out var minExact) &&
            minExact.ValueKind is JsonValueKind.True or JsonValueKind.False)
            total += sizeof(bool);
        if (_metadata.TryGetProperty("isMaxValueExact", out var maxExact) &&
            maxExact.ValueKind is JsonValueKind.True or JsonValueKind.False)
            total += sizeof(bool);
        return total;
    }

    internal object Decode(string propertyName)
    {
        var value = _metadata.GetProperty(propertyName);
        if (value.ValueKind == JsonValueKind.Null) throw new InvalidOperationException("Statistics do not contain min/max values.");
        var bytes = new byte[value.GetArrayLength()];
        var index = 0;
        foreach (var element in value.EnumerateArray()) bytes[index++] = element.GetByte();
        return PhysicalType switch
        {
            PhysicalType.Boolean when bytes.Length >= 1 => bytes[0] != 0,
            PhysicalType.Int32 when bytes.Length >= 4 => BinaryPrimitives.ReadInt32LittleEndian(bytes),
            PhysicalType.Int64 when bytes.Length >= 8 => BinaryPrimitives.ReadInt64LittleEndian(bytes),
            PhysicalType.Int96 when bytes.Length >= 12 => new Int96(
                BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8, 4))),
            PhysicalType.Float when bytes.Length >= 4 => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes)),
            PhysicalType.Double when bytes.Length >= 8 => BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(bytes)),
            PhysicalType.ByteArray => bytes,
            PhysicalType.FixedLenByteArray => bytes,
            _ => throw new ParquetException("Statistics min/max bytes do not match their physical type.")
        };
    }

    private readonly JsonElement _metadata;
}

public sealed class Statistics<TValue> : Statistics
{
    internal Statistics(JsonElement metadata) : base(metadata) { }
    public TValue Max => (TValue)MaxUntyped;
    public override object MaxUntyped => base.MaxUntyped;
    public TValue Min => (TValue)MinUntyped;
    public override object MinUntyped => base.MinUntyped;
}
