using System;

namespace ParquetSharpRust;

public enum TimeUnit { Unknown = 0, Millis = 1, Micros = 2, Nanos = 3 }

public abstract class LogicalType : IDisposable, IEquatable<LogicalType>
{
    internal LogicalType() { }
    public LogicalTypeEnum Type => this switch
    {
        NoneLogicalType => LogicalTypeEnum.None,
        StringLogicalType => LogicalTypeEnum.String,
        DecimalLogicalType => LogicalTypeEnum.Decimal,
        UuidLogicalType => LogicalTypeEnum.Uuid,
        TimestampLogicalType => LogicalTypeEnum.Timestamp,
        TimeLogicalType => LogicalTypeEnum.Time,
        IntLogicalType => LogicalTypeEnum.Int,
        DateLogicalType => LogicalTypeEnum.Date,
        EnumLogicalType => LogicalTypeEnum.Enum,
        JsonLogicalType => LogicalTypeEnum.Json,
        BsonLogicalType => LogicalTypeEnum.Bson,
        Float16LogicalType => LogicalTypeEnum.Float16,
        IntervalLogicalType => LogicalTypeEnum.Interval,
        ListLogicalType => LogicalTypeEnum.List,
        MapLogicalType => LogicalTypeEnum.Map,
        NullLogicalType => LogicalTypeEnum.Nil,
        VariantLogicalType => LogicalTypeEnum.Variant,
        FileLogicalType => LogicalTypeEnum.File,
        GeometryLogicalType => LogicalTypeEnum.Geometry,
        GeographyLogicalType => LogicalTypeEnum.Geography,
        _ => throw new InvalidOperationException("Unsupported logical type.")
    };

    public bool Equals(LogicalType? other)
    {
        if (other == null || Type != other.Type) return false;
        return (this, other) switch
        {
            (DecimalLogicalType left, DecimalLogicalType right) => left.Precision == right.Precision && left.Scale == right.Scale,
            (TimestampLogicalType left, TimestampLogicalType right) => left.IsAdjustedToUtc == right.IsAdjustedToUtc && left.TimeUnit == right.TimeUnit,
            (TimeLogicalType left, TimeLogicalType right) => left.IsAdjustedToUtc == right.IsAdjustedToUtc && left.TimeUnit == right.TimeUnit,
            (IntLogicalType left, IntLogicalType right) => left.BitWidth == right.BitWidth && left.IsSigned == right.IsSigned,
            (VariantLogicalType left, VariantLogicalType right) => left.SpecificationVersion == right.SpecificationVersion,
            (GeometryLogicalType left, GeometryLogicalType right) => string.Equals(left.Crs, right.Crs, StringComparison.Ordinal),
            (GeographyLogicalType left, GeographyLogicalType right) => string.Equals(left.Crs, right.Crs, StringComparison.Ordinal) && left.Algorithm == right.Algorithm,
            _ => true
        };
    }

    public override bool Equals(object? obj) => obj is LogicalType other && Equals(other);

    public override int GetHashCode() => this switch
    {
        DecimalLogicalType d => HashCode.Combine(Type, d.Precision, d.Scale),
        TimestampLogicalType ts => HashCode.Combine(Type, ts.IsAdjustedToUtc, ts.TimeUnit),
        TimeLogicalType t => HashCode.Combine(Type, t.IsAdjustedToUtc, t.TimeUnit),
        IntLogicalType i => HashCode.Combine(Type, i.BitWidth, i.IsSigned),
        VariantLogicalType v => HashCode.Combine(Type, v.SpecificationVersion),
        GeometryLogicalType g => HashCode.Combine(Type, g.Crs),
        GeographyLogicalType g => HashCode.Combine(Type, g.Crs, g.Algorithm),
        _ => Type.GetHashCode()
    };

    public override string ToString() => this switch
    {
        DecimalLogicalType number => FormattableString.Invariant($"Decimal(precision={number.Precision}, scale={number.Scale})"),
        IntLogicalType integer => FormattableString.Invariant($"Int(bitWidth={integer.BitWidth}, isSigned={Boolean(integer.IsSigned)})"),
        TimeLogicalType time => $"Time(isAdjustedToUTC={Boolean(time.IsAdjustedToUtc)}, timeUnit={UnitName(time.TimeUnit)})",
        TimestampLogicalType timestamp => $"Timestamp(isAdjustedToUTC={Boolean(timestamp.IsAdjustedToUtc)}, timeUnit={UnitName(timestamp.TimeUnit)}, is_from_converted_type={Boolean(timestamp.IsFromConvertedType)}, force_set_converted_type={Boolean(timestamp.ForceSetConvertedType)})",
        VariantLogicalType variant => FormattableString.Invariant($"Variant({variant.SpecificationVersion})"),
        GeometryLogicalType geometry => string.IsNullOrEmpty(geometry.Crs)
            ? "Geometry"
            : $"Geometry(crs={geometry.Crs})",
        GeographyLogicalType geography => string.IsNullOrEmpty(geography.Crs)
            ? $"Geography(algorithm={geography.Algorithm})"
            : $"Geography(crs={geography.Crs}, algorithm={geography.Algorithm})",
        UuidLogicalType => "UUID",
        JsonLogicalType => "JSON",
        BsonLogicalType => "BSON",
        IntervalLogicalType => "Interval",
        NullLogicalType => "Null",
        Float16LogicalType => "Float16",
        _ => Type.ToString()
    };

    private static string Boolean(bool value) => value ? "true" : "false";
    private static string UnitName(TimeUnit unit) => unit switch
    {
        TimeUnit.Millis => "milliseconds",
        TimeUnit.Micros => "microseconds",
        TimeUnit.Nanos => "nanoseconds",
        _ => throw new InvalidOperationException("Unsupported time unit.")
    };

    public static LogicalType None() => new NoneLogicalType();
    public static LogicalType String() => new StringLogicalType();
    public static LogicalType Decimal(int precision, int scale = 0) => new DecimalLogicalType(precision, scale);
    public static LogicalType Uuid() => new UuidLogicalType();
    public static LogicalType Timestamp(bool isAdjustedToUtc, TimeUnit timeUnit) =>
        Timestamp(isAdjustedToUtc, timeUnit, forceSetConvertedType: false);
    public static LogicalType Timestamp(bool isAdjustedToUtc, TimeUnit timeUnit, bool forceSetConvertedType) =>
        new TimestampLogicalType(isAdjustedToUtc, timeUnit, forceSetConvertedType);
    public static LogicalType Time(bool isAdjustedToUtc, TimeUnit timeUnit) => new TimeLogicalType(isAdjustedToUtc, timeUnit);
    public static LogicalType Int(int bitWidth, bool isSigned) => new IntLogicalType(bitWidth, isSigned);
    public static LogicalType Date() => new DateLogicalType();
    public static LogicalType Enum() => new EnumLogicalType();
    public static LogicalType Json() => new JsonLogicalType();
    public static LogicalType Bson() => new BsonLogicalType();
    public static LogicalType Float16() => new Float16LogicalType();
    public static LogicalType Interval() => new IntervalLogicalType();
    public static LogicalType List() => new ListLogicalType();
    public static LogicalType Map() => new MapLogicalType();
    public static LogicalType Null() => new NullLogicalType();
    public static LogicalType Variant(sbyte specificationVersion = VariantLogicalType.DefaultSpecificationVersion) =>
        new VariantLogicalType(specificationVersion);
    public static LogicalType File() => new FileLogicalType();
    public static GeometryLogicalType Geometry(string? crs = null) => new GeometryLogicalType(crs);
    public static GeographyLogicalType Geography(
        string? crs = null,
        EdgeInterpolationAlgorithm algorithm = EdgeInterpolationAlgorithm.Spherical) =>
        new GeographyLogicalType(crs, algorithm);

    internal LogicalType Clone() => this switch
    {
        DecimalLogicalType number => Decimal(number.Precision, number.Scale),
        IntLogicalType integer => Int(integer.BitWidth, integer.IsSigned),
        TimestampLogicalType timestamp => Timestamp(
            timestamp.IsAdjustedToUtc, timestamp.TimeUnit, timestamp.ForceSetConvertedType),
        TimeLogicalType time => Time(time.IsAdjustedToUtc, time.TimeUnit),
        DateLogicalType => Date(),
        StringLogicalType => String(),
        UuidLogicalType => Uuid(),
        EnumLogicalType => Enum(),
        JsonLogicalType => Json(),
        BsonLogicalType => Bson(),
        Float16LogicalType => Float16(),
        IntervalLogicalType => Interval(),
        ListLogicalType => List(),
        MapLogicalType => Map(),
        NullLogicalType => Null(),
        VariantLogicalType variant => Variant(variant.SpecificationVersion),
        FileLogicalType => File(),
        GeometryLogicalType geometry => Geometry(geometry.Crs),
        GeographyLogicalType geography => Geography(geography.Crs, geography.Algorithm),
        _ => None()
    };

    public void Dispose() { }
}

public sealed class NoneLogicalType : LogicalType { internal NoneLogicalType() { } }
public sealed class StringLogicalType : LogicalType { internal StringLogicalType() { } }
public sealed class UuidLogicalType : LogicalType { internal UuidLogicalType() { } }
public sealed class DateLogicalType : LogicalType { internal DateLogicalType() { } }
public sealed class EnumLogicalType : LogicalType { internal EnumLogicalType() { } }
public sealed class JsonLogicalType : LogicalType { internal JsonLogicalType() { } }
public sealed class BsonLogicalType : LogicalType { internal BsonLogicalType() { } }
public sealed class Float16LogicalType : LogicalType { internal Float16LogicalType() { } }
public sealed class IntervalLogicalType : LogicalType { internal IntervalLogicalType() { } }
public sealed class ListLogicalType : LogicalType { internal ListLogicalType() { } }
public sealed class MapLogicalType : LogicalType { internal MapLogicalType() { } }
public sealed class NullLogicalType : LogicalType { internal NullLogicalType() { } }
public sealed class FileLogicalType : LogicalType { internal FileLogicalType() { } }

public sealed class DecimalLogicalType : LogicalType
{
    internal DecimalLogicalType(int precision, int scale)
    {
        if (precision < 1 || precision > 29) throw new ArgumentOutOfRangeException(nameof(precision));
        if (scale < 0 || scale > precision || scale > 28) throw new ArgumentOutOfRangeException(nameof(scale));
        Precision = precision;
        Scale = scale;
    }
    public int Precision { get; }
    public int Scale { get; }
}

public sealed class TimestampLogicalType : LogicalType
{
    internal TimestampLogicalType(bool isAdjustedToUtc, TimeUnit timeUnit, bool forceSetConvertedType = false)
    {
        ValidateUnit(timeUnit);
        IsAdjustedToUtc = isAdjustedToUtc;
        TimeUnit = timeUnit;
        ForceSetConvertedType = forceSetConvertedType;
    }
    public bool IsAdjustedToUtc { get; }
    public TimeUnit TimeUnit { get; }
    public bool ForceSetConvertedType { get; }
    public bool IsFromConvertedType => false;
    internal static void ValidateUnit(TimeUnit unit)
    {
        if (unit != TimeUnit.Millis && unit != TimeUnit.Micros && unit != TimeUnit.Nanos)
            throw new NotSupportedException("Unsupported temporal unit.");
    }
}

public sealed class TimeLogicalType : LogicalType
{
    internal TimeLogicalType(bool isAdjustedToUtc, TimeUnit timeUnit)
    {
        TimestampLogicalType.ValidateUnit(timeUnit);
        IsAdjustedToUtc = isAdjustedToUtc;
        TimeUnit = timeUnit;
    }
    public bool IsAdjustedToUtc { get; }
    public TimeUnit TimeUnit { get; }
}

public sealed class IntLogicalType : LogicalType
{
    internal IntLogicalType(int bitWidth, bool isSigned)
    {
        if (bitWidth != 8 && bitWidth != 16 && bitWidth != 32 && bitWidth != 64)
            throw new ArgumentOutOfRangeException(nameof(bitWidth));
        BitWidth = bitWidth;
        IsSigned = isSigned;
    }
    public int BitWidth { get; }
    public bool IsSigned { get; }
}

public sealed class VariantLogicalType : LogicalType
{
    public const sbyte DefaultSpecificationVersion = 1;

    internal VariantLogicalType(sbyte specificationVersion = DefaultSpecificationVersion)
    {
        if (specificationVersion <= 0)
            throw new ParquetException("Specification version must be positive");
        SpecificationVersion = specificationVersion;
    }

    public sbyte SpecificationVersion { get; }
}

public enum EdgeInterpolationAlgorithm
{
    Spherical = 0,
    Vincenty = 1,
    Thomas = 2,
    Andoyer = 3,
    Karney = 4
}

public sealed class GeometryLogicalType : LogicalType
{
    internal GeometryLogicalType(string? crs = null)
        => Crs = string.IsNullOrEmpty(crs) ? null : crs;

    public string? Crs { get; }
}

public sealed class GeographyLogicalType : LogicalType
{
    internal GeographyLogicalType(
        string? crs = null,
        EdgeInterpolationAlgorithm algorithm = EdgeInterpolationAlgorithm.Spherical)
    {
        if (!System.Enum.IsDefined(typeof(EdgeInterpolationAlgorithm), algorithm))
            throw new ArgumentOutOfRangeException(nameof(algorithm), $"Unsupported edge interpolation algorithm: {algorithm}.");
        Crs = string.IsNullOrEmpty(crs) ? null : crs;
        Algorithm = algorithm;
    }

    public string? Crs { get; }
    public EdgeInterpolationAlgorithm Algorithm { get; }
}

