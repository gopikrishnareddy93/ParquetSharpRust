using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ParquetSharpRust;

/// <summary>
/// Spatial bounding box for a <c>GEOMETRY</c> or <c>GEOGRAPHY</c> column chunk.
/// </summary>
public sealed class BoundingBox : IEquatable<BoundingBox>
{
    public BoundingBox(
        double xMin,
        double xMax,
        double yMin,
        double yMax,
        double? zMin = null,
        double? zMax = null,
        double? mMin = null,
        double? mMax = null)
    {
        if (zMin.HasValue != zMax.HasValue)
            throw new ArgumentException("ZMin and ZMax must either both be present or both be null.");
        if (mMin.HasValue != mMax.HasValue)
            throw new ArgumentException("MMin and MMax must either both be present or both be null.");

        XMin = xMin;
        XMax = xMax;
        YMin = yMin;
        YMax = yMax;
        ZMin = zMin;
        ZMax = zMax;
        MMin = mMin;
        MMax = mMax;
    }

    public double XMin { get; }
    public double XMax { get; }
    public double YMin { get; }
    public double YMax { get; }
    public double? ZMin { get; }
    public double? ZMax { get; }
    public double? MMin { get; }
    public double? MMax { get; }

    internal static BoundingBox? FromJson(JsonElement element)
    {
        if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;

        var xMin = ReadDouble(element.GetProperty("xMin"));
        var xMax = ReadDouble(element.GetProperty("xMax"));
        var yMin = ReadDouble(element.GetProperty("yMin"));
        var yMax = ReadDouble(element.GetProperty("yMax"));
        var zMin = element.TryGetProperty("zMin", out var zm) ? ReadNullableDouble(zm) : null;
        var zMax = element.TryGetProperty("zMax", out var zx) ? ReadNullableDouble(zx) : null;
        var mMin = element.TryGetProperty("mMin", out var mm) ? ReadNullableDouble(mm) : null;
        var mMax = element.TryGetProperty("mMax", out var mx) ? ReadNullableDouble(mx) : null;

        return new BoundingBox(
            xMin,
            xMax,
            yMin,
            yMax,
            zMin.HasValue && zMax.HasValue ? zMin : null,
            zMin.HasValue && zMax.HasValue ? zMax : null,
            mMin.HasValue && mMax.HasValue ? mMin : null,
            mMin.HasValue && mMax.HasValue ? mMax : null);
    }

    private static double ReadDouble(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Number => element.GetDouble(),
        JsonValueKind.String => element.GetString() switch
        {
            "NaN" => double.NaN,
            "Infinity" => double.PositiveInfinity,
            "-Infinity" => double.NegativeInfinity,
            var s => double.Parse(s!, System.Globalization.CultureInfo.InvariantCulture)
        },
        _ => throw new ParquetException("Invalid bounding box coordinate in metadata.")
    };

    private static double? ReadNullableDouble(JsonElement element) =>
        element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
            ? null
            : ReadDouble(element);

    public bool Equals(BoundingBox? other) =>
        other is not null &&
        XMin.Equals(other.XMin) &&
        XMax.Equals(other.XMax) &&
        YMin.Equals(other.YMin) &&
        YMax.Equals(other.YMax) &&
        Nullable.Equals(ZMin, other.ZMin) &&
        Nullable.Equals(ZMax, other.ZMax) &&
        Nullable.Equals(MMin, other.MMin) &&
        Nullable.Equals(MMax, other.MMax);

    public override bool Equals(object? obj) => Equals(obj as BoundingBox);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(XMin);
        hash.Add(XMax);
        hash.Add(YMin);
        hash.Add(YMax);
        hash.Add(ZMin);
        hash.Add(ZMax);
        hash.Add(MMin);
        hash.Add(MMax);
        return hash.ToHashCode();
    }

    public override string ToString() =>
        $"BoundingBox(x=[{XMin}, {XMax}], y=[{YMin}, {YMax}]" +
        (ZMin.HasValue ? $", z=[{ZMin}, {ZMax}]" : string.Empty) +
        (MMin.HasValue ? $", m=[{MMin}, {MMax}]" : string.Empty) +
        ")";
}

/// <summary>
/// Parquet 2.11.0 GeospatialStatistics for a <c>GEOMETRY</c> or <c>GEOGRAPHY</c> column chunk.
/// </summary>
public sealed class GeospatialStatistics : IEquatable<GeospatialStatistics>
{
    public GeospatialStatistics(BoundingBox? boundingBox, IReadOnlyList<int>? geospatialTypes)
    {
        BoundingBox = boundingBox;
        GeospatialTypes = geospatialTypes?.ToArray();
    }

    /// <summary>
    /// Spatial bounding box across all non-null geometry values in the column chunk, or <c>null</c> if omitted.
    /// </summary>
    public BoundingBox? BoundingBox { get; }

    /// <summary>
    /// Distinct ISO WKB geometry type codes present in the column chunk, or <c>null</c> if omitted.
    /// </summary>
    public IReadOnlyList<int>? GeospatialTypes { get; }

    internal static GeospatialStatistics? FromJson(JsonElement element)
    {
        if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;

        var boundingBox = element.TryGetProperty("boundingBox", out var bbox)
            ? BoundingBox.FromJson(bbox)
            : null;

        int[]? geospatialTypes = null;
        if (element.TryGetProperty("geospatialTypes", out var types) && types.ValueKind == JsonValueKind.Array)
        {
            geospatialTypes = new int[types.GetArrayLength()];
            var idx = 0;
            foreach (var v in types.EnumerateArray())
                geospatialTypes[idx++] = v.GetInt32();
        }

        return new GeospatialStatistics(boundingBox, geospatialTypes);
    }

    public bool Equals(GeospatialStatistics? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (!Equals(BoundingBox, other.BoundingBox)) return false;
        if (GeospatialTypes is null != other.GeospatialTypes is null) return false;
        if (GeospatialTypes is not null && !GeospatialTypes.SequenceEqual(other.GeospatialTypes!)) return false;
        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as GeospatialStatistics);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(BoundingBox);
        if (GeospatialTypes is not null)
            foreach (var v in GeospatialTypes) hash.Add(v);
        return hash.ToHashCode();
    }

    public override string ToString()
    {
        var typesText = GeospatialTypes is null ? "null" : $"[{string.Join(", ", GeospatialTypes)}]";
        return $"GeospatialStatistics(boundingBox={BoundingBox?.ToString() ?? "null"}, types={typesText})";
    }
}

