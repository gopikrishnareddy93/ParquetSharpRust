using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text.Json;

namespace ParquetSharpRust;

public class ColumnIndex : IDisposable
{
    internal ColumnIndex(JsonElement metadata)
    {
        _metadata = metadata.Clone();
    }

    public PhysicalType PhysicalType => ParsePhysicalType(_metadata.GetProperty("physicalType").GetString());
    public int NumPages => _metadata.GetProperty("nullPages").GetArrayLength();
    public BoundaryOrder BoundaryOrder => _metadata.GetProperty("boundaryOrder").GetString() switch
    {
        "ASCENDING" => BoundaryOrder.Ascending,
        "DESCENDING" => BoundaryOrder.Descending,
        _ => BoundaryOrder.Unordered
    };
    public bool IsSorted => BoundaryOrder != BoundaryOrder.Unordered;
    public bool HasNullCounts =>
        _metadata.TryGetProperty("nullCounts", out var values) && values.ValueKind == JsonValueKind.Array;

    public IReadOnlyList<bool> NullPages
    {
        get
        {
            var pages = _metadata.GetProperty("nullPages");
            var result = new bool[pages.GetArrayLength()];
            var index = 0;
            foreach (var page in pages.EnumerateArray())
            {
                result[index++] = page.GetBoolean();
            }
            return result;
        }
    }

    public IReadOnlyList<long>? NullCounts => ReadOptionalInt64List("nullCounts");
    public IReadOnlyList<long>? NanCounts => ReadOptionalInt64List("nanCounts");
    public IReadOnlyList<long>? RepetitionLevelHistograms => ReadOptionalInt64List("repetitionLevelHistograms");
    public IReadOnlyList<long>? DefinitionLevelHistograms => ReadOptionalInt64List("definitionLevelHistograms");

    public IReadOnlyList<byte[]?> MinValuesBytes => ReadRawBytesList("minValues");
    public IReadOnlyList<byte[]?> MaxValuesBytes => ReadRawBytesList("maxValues");

    public virtual IReadOnlyList<object?> MinValuesUntyped => DecodeUntypedValues("minValues");
    public virtual IReadOnlyList<object?> MaxValuesUntyped => DecodeUntypedValues("maxValues");

    public bool IsNullPage(int pageIndex)
    {
        var pages = _metadata.GetProperty("nullPages");
        if ((uint)pageIndex >= (uint)pages.GetArrayLength())
            throw new ArgumentOutOfRangeException(nameof(pageIndex));
        return pages[pageIndex].GetBoolean();
    }

    public long? GetNullCount(int pageIndex) => GetOptionalCount("nullCounts", pageIndex);
    public long? GetNanCount(int pageIndex) => GetOptionalCount("nanCounts", pageIndex);

    public IReadOnlyList<long>? GetRepetitionLevelHistogram(int pageIndex) =>
        GetPageHistogram("repetitionLevelHistograms", pageIndex);

    public IReadOnlyList<long>? GetDefinitionLevelHistogram(int pageIndex) =>
        GetPageHistogram("definitionLevelHistograms", pageIndex);

    internal static ColumnIndex Create(JsonElement metadata) =>
        ParsePhysicalType(metadata.GetProperty("physicalType").GetString()) switch
        {
            PhysicalType.Boolean => new ColumnIndex<bool>(metadata),
            PhysicalType.Int32 => new ColumnIndex<int>(metadata),
            PhysicalType.Int64 => new ColumnIndex<long>(metadata),
            PhysicalType.Int96 => new ColumnIndex<Int96>(metadata),
            PhysicalType.Float => new ColumnIndex<float>(metadata),
            PhysicalType.Double => new ColumnIndex<double>(metadata),
            PhysicalType.ByteArray or PhysicalType.FixedLenByteArray => new ColumnIndex<byte[]>(metadata),
            _ => new ColumnIndex(metadata)
        };

    public void Dispose() { }

    internal object? DecodePageValue(string propertyName, int pageIndex)
    {
        var values = _metadata.GetProperty(propertyName);
        if ((uint)pageIndex >= (uint)values.GetArrayLength())
            throw new ArgumentOutOfRangeException(nameof(pageIndex));
        return DecodeElement(values[pageIndex]);
    }

    internal TValue[] DecodeTypedValues<TValue>(string propertyName)
    {
        var values = _metadata.GetProperty(propertyName);
        var result = new TValue[values.GetArrayLength()];
        var index = 0;
        foreach (var element in values.EnumerateArray())
        {
            var decoded = DecodeElement(element);
            result[index++] = decoded is TValue typed ? typed : default!;
        }
        return result;
    }

    private object?[] DecodeUntypedValues(string propertyName)
    {
        var values = _metadata.GetProperty(propertyName);
        var result = new object?[values.GetArrayLength()];
        var index = 0;
        foreach (var element in values.EnumerateArray())
        {
            result[index++] = DecodeElement(element);
        }
        return result;
    }

    private object? DecodeElement(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        var bytes = new byte[value.GetArrayLength()];
        var index = 0;
        foreach (var element in value.EnumerateArray())
        {
            bytes[index++] = element.GetByte();
        }
        return PhysicalType switch
        {
            PhysicalType.Boolean when bytes.Length >= 1 => bytes[0] != 0,
            PhysicalType.Int32 when bytes.Length >= 4 => BinaryPrimitives.ReadInt32LittleEndian(bytes),
            PhysicalType.Int64 when bytes.Length >= 8 => BinaryPrimitives.ReadInt64LittleEndian(bytes),
            PhysicalType.Int96 when bytes.Length >= 12 => new Int96(
                BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8, 4))),
            PhysicalType.Float when bytes.Length >= 4 =>
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes)),
            PhysicalType.Double when bytes.Length >= 8 =>
                BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(bytes)),
            PhysicalType.ByteArray => bytes,
            PhysicalType.FixedLenByteArray => bytes,
            _ => throw new ParquetException("ColumnIndex min/max bytes do not match their physical type.")
        };
    }

    private byte[]?[] ReadRawBytesList(string propertyName)
    {
        var values = _metadata.GetProperty(propertyName);
        var result = new byte[]?[values.GetArrayLength()];
        var index = 0;
        foreach (var element in values.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.Null)
            {
                result[index++] = null;
                continue;
            }
            var bytes = new byte[element.GetArrayLength()];
            var byteIndex = 0;
            foreach (var b in element.EnumerateArray())
            {
                bytes[byteIndex++] = b.GetByte();
            }
            result[index++] = bytes;
        }
        return result;
    }

    private long[]? ReadOptionalInt64List(string propertyName)
    {
        if (!_metadata.TryGetProperty(propertyName, out var values) || values.ValueKind == JsonValueKind.Null)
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

    private long? GetOptionalCount(string propertyName, int pageIndex)
    {
        if ((uint)pageIndex >= (uint)NumPages)
            throw new ArgumentOutOfRangeException(nameof(pageIndex));
        if (!_metadata.TryGetProperty(propertyName, out var values) || values.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if ((uint)pageIndex >= (uint)values.GetArrayLength())
        {
            return null;
        }
        return values[pageIndex].GetInt64();
    }

    private IReadOnlyList<long>? GetPageHistogram(string propertyName, int pageIndex)
    {
        var numPages = NumPages;
        if ((uint)pageIndex >= (uint)numPages)
            throw new ArgumentOutOfRangeException(nameof(pageIndex));
        var all = ReadOptionalInt64List(propertyName);
        if (all == null || numPages == 0 || all.Length % numPages != 0)
        {
            return null;
        }
        var stride = all.Length / numPages;
        var slice = new long[stride];
        Array.Copy(all, pageIndex * stride, slice, 0, stride);
        return slice;
    }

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
        _ => throw new ParquetException("Reader returned an unsupported column index physical type.")
    };

    private readonly JsonElement _metadata;
}

public sealed class ColumnIndex<TValue> : ColumnIndex
{
    internal ColumnIndex(JsonElement metadata) : base(metadata) { }

    public IReadOnlyList<TValue> MinValues => DecodeTypedValues<TValue>("minValues");
    public IReadOnlyList<TValue> MaxValues => DecodeTypedValues<TValue>("maxValues");

    public TValue GetMinValue(int pageIndex)
    {
        var value = DecodePageValue("minValues", pageIndex);
        if (value is null)
            throw new InvalidOperationException($"Page {pageIndex} is a null page and has no minimum value.");
        return (TValue)value;
    }

    public TValue GetMaxValue(int pageIndex)
    {
        var value = DecodePageValue("maxValues", pageIndex);
        if (value is null)
            throw new InvalidOperationException($"Page {pageIndex} is a null page and has no maximum value.");
        return (TValue)value;
    }

    public bool TryGetMinValue(int pageIndex, out TValue value)
    {
        var decoded = DecodePageValue("minValues", pageIndex);
        if (decoded is TValue typed)
        {
            value = typed;
            return true;
        }
        value = default!;
        return false;
    }

    public bool TryGetMaxValue(int pageIndex, out TValue value)
    {
        var decoded = DecodePageValue("maxValues", pageIndex);
        if (decoded is TValue typed)
        {
            value = typed;
            return true;
        }
        value = default!;
        return false;
    }
}
