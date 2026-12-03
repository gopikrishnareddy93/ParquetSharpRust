using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Numerics;
using System.Text.Json;
using ParquetSharpRust.Schema;

namespace ParquetSharpRust;

public sealed class ColumnDescriptor
{
    internal ColumnDescriptor(PrimitiveNode node)
        : this(CreateColumn(node), node.LogicalType is DecimalLogicalType
            && node.PhysicalType is PhysicalType.Int32 or PhysicalType.Int64)
    {
        Nullable = node.Repetition == Repetition.Optional;
        SchemaNode = node;
        ColumnOrder = node.ColumnOrder;
        if (PhysicalType != node.PhysicalType || !LogicalType.Equals(node.LogicalType))
            throw new NotSupportedException($"Unsupported physical/logical combination for schema leaf '{node.Name}'.");
    }

    private static Column CreateColumn(PrimitiveNode node)
    {
        if (node.Repetition == Repetition.Repeated)
            throw new NotSupportedException("Repeated primitive leaves are not supported for writing.");
        var isOptional = node.Repetition == Repetition.Optional;
        var type = node.LogicalType switch
        {
            IntLogicalType integer => (integer.BitWidth, integer.IsSigned) switch
            {
                (8, true) => isOptional ? typeof(sbyte?) : typeof(sbyte),
                (8, false) => isOptional ? typeof(byte?) : typeof(byte),
                (16, true) => isOptional ? typeof(short?) : typeof(short),
                (16, false) => isOptional ? typeof(ushort?) : typeof(ushort),
                (32, true) => isOptional ? typeof(int?) : typeof(int),
                (32, false) => isOptional ? typeof(uint?) : typeof(uint),
                (64, true) => isOptional ? typeof(long?) : typeof(long),
                (64, false) => isOptional ? typeof(ulong?) : typeof(ulong),
                _ => throw new NotSupportedException("Unsupported integer bit width.")
            },
            StringLogicalType => typeof(string),
            DecimalLogicalType => isOptional ? typeof(decimal?) : typeof(decimal),
            UuidLogicalType => isOptional ? typeof(Guid?) : typeof(Guid),
            Float16LogicalType => node.PhysicalType == PhysicalType.FixedLenByteArray && node.TypeLength == 2
                ? (isOptional ? typeof(Half?) : typeof(Half))
                : throw new NotSupportedException($"Unsupported physical/logical combination for schema leaf '{node.Name}'."),
            IntervalLogicalType => node.PhysicalType == PhysicalType.FixedLenByteArray && node.TypeLength == 12
                ? typeof(byte[])
                : throw new NotSupportedException($"Unsupported physical/logical combination for schema leaf '{node.Name}'."),
            TimestampLogicalType { TimeUnit: TimeUnit.Nanos } => isOptional ? typeof(DateTimeNanos?) : typeof(DateTimeNanos),
            TimestampLogicalType => isOptional ? typeof(DateTime?) : typeof(DateTime),
            TimeLogicalType { TimeUnit: TimeUnit.Nanos } => isOptional ? typeof(TimeSpanNanos?) : typeof(TimeSpanNanos),
            TimeLogicalType => isOptional ? typeof(TimeSpan?) : typeof(TimeSpan),
            DateLogicalType => isOptional ? typeof(Date?) : typeof(Date),
            EnumLogicalType or JsonLogicalType => node.PhysicalType == PhysicalType.ByteArray
                ? typeof(string)
                : throw new NotSupportedException($"Unsupported schema physical type {node.PhysicalType}."),
            GeometryLogicalType or GeographyLogicalType => node.PhysicalType == PhysicalType.ByteArray
                ? typeof(byte[])
                : throw new NotSupportedException($"Unsupported schema physical type {node.PhysicalType}."),
            NoneLogicalType or NullLogicalType or BsonLogicalType => node.PhysicalType switch
            {
                PhysicalType.Boolean => isOptional ? typeof(bool?) : typeof(bool),
                PhysicalType.Int32 => isOptional ? typeof(int?) : typeof(int),
                PhysicalType.Int64 => isOptional ? typeof(long?) : typeof(long),
                PhysicalType.Int96 when node.LogicalType is NoneLogicalType => isOptional ? typeof(Int96?) : typeof(Int96),
                PhysicalType.Float => isOptional ? typeof(float?) : typeof(float),
                PhysicalType.Double => isOptional ? typeof(double?) : typeof(double),
                PhysicalType.ByteArray => typeof(byte[]),
                PhysicalType.FixedLenByteArray when node.LogicalType is NoneLogicalType or NullLogicalType && node.TypeLength > 0 => typeof(byte[]),
                _ => throw new NotSupportedException($"Unsupported schema physical type {node.PhysicalType}.")
            },
            _ => throw new NotSupportedException($"Unsupported leaf annotation {node.LogicalType.Type}.")
        };
        return new Column(type, node.Name, node.LogicalType,
            node.TypeLength, node.FieldId);
    }

    internal ColumnDescriptor(Column column, bool storeDecimalAsInteger = false)
    {
        Name = column.Name;
        FieldId = column.FieldId;
        _path = new[] { column.Name };
        Type = System.Nullable.GetUnderlyingType(column.LogicalSystemType) ?? column.LogicalSystemType;
        Nullable = System.Nullable.GetUnderlyingType(column.LogicalSystemType) != null || !Type.IsValueType;
        Length = column.Length;
        var logical = column.LogicalTypeOverride;
        if (Type == typeof(bool)) Physical = 0;
        else if (Type == typeof(sbyte) || Type == typeof(byte) || Type == typeof(short) || Type == typeof(ushort) || Type == typeof(int) || Type == typeof(uint))
        {
            Physical = 1; Logical = 1;
            BitWidth = Type == typeof(sbyte) || Type == typeof(byte) ? 8 : Type == typeof(short) || Type == typeof(ushort) ? 16 : 32;
            Signed = Type == typeof(sbyte) || Type == typeof(short) || Type == typeof(int);
        }
        else if (Type == typeof(long) || Type == typeof(ulong)) { Physical = 2; Logical = 1; BitWidth = 64; Signed = Type == typeof(long); }
        else if (Type == typeof(Int96)) Physical = 7;
        else if (Type == typeof(float)) Physical = 3;
        else if (Type == typeof(double)) Physical = 4;
        else if (Type == typeof(Half)) { Physical = 6; Logical = 11; Length = column.Length == -1 ? 2 : column.Length; }
        else if (Type == typeof(string)) { Physical = 5; Logical = 2; }
        else if (Type == typeof(byte[]) || Type == typeof(ByteArray)) Physical = 5;
        else if (Type == typeof(FixedLenByteArray))
        {
            Physical = 6;
            if (column.Length <= 0 && logical is not IntervalLogicalType)
                throw new ArgumentOutOfRangeException(nameof(column), "Fixed-length byte array length must be positive.");
        }
        else if (Type == typeof(Guid)) { Physical = 6; Logical = 4; Length = column.Length == -1 ? 16 : column.Length; }
        else if (Type == typeof(decimal))
        {
            if (!(logical is DecimalLogicalType number)) throw new ArgumentException("Decimal columns require a DecimalLogicalType override.");
            Physical = 6; Logical = 3; Precision = number.Precision; Scale = number.Scale;
            if (Length == -1)
            {
                Length = Precision == 29 ? 16 : 1;
                while ((BigInteger.One << (Length * 8 - 1)) - 1 < BigInteger.Pow(10, Precision) - 1) ++Length;
            }
            if (Length < 1 || Length > 16 || (BigInteger.One << (Length * 8 - 1)) - 1 < BigInteger.Pow(10, Precision) - 1)
                throw new ArgumentException("Decimal length cannot represent the requested precision.");
            if (storeDecimalAsInteger && Precision <= 18)
            {
                Physical = Precision <= 9 ? 1u : 2u;
                Length = -1;
            }
        }
        else if (Type == typeof(DateTime)) { Physical = 2; Logical = 5; Unit = TimeUnit.Micros; Adjusted = true; }
        else if (Type == typeof(DateTimeNanos)) { Physical = 2; Logical = 5; Unit = TimeUnit.Nanos; Adjusted = true; }
        else if (Type == typeof(TimeSpan)) { Physical = 2; Logical = 6; Unit = TimeUnit.Micros; Adjusted = true; }
        else if (Type == typeof(TimeSpanNanos)) { Physical = 2; Logical = 6; Unit = TimeUnit.Nanos; Adjusted = true; }
        else if (Type == typeof(DateOnly) || Type == typeof(Date)) { Physical = 1; Logical = 7; }
        else if (Type == typeof(TimeOnly)) { Physical = 2; Logical = 6; Unit = TimeUnit.Micros; Adjusted = true; }
        else throw new NotSupportedException($"Unsupported logical type {Type}.");

        if (column.Length != -1 && Type != typeof(decimal) && Type != typeof(Guid) && Type != typeof(Half)
            && Type != typeof(byte[]) && Type != typeof(FixedLenByteArray))
            throw new ArgumentException("Length can only be set for fixed-length columns.");
        if (Type == typeof(Guid) && Length != 16) throw new ArgumentException("Guid requires length 16.");
        if (Type == typeof(Half) && Length != 2) throw new ArgumentException("Half requires length 2.");
        if ((Type == typeof(byte[]) || Type == typeof(FixedLenByteArray)) && column.Length != -1 && logical is not IntervalLogicalType)
        {
            if (column.Length <= 0)
                throw new ArgumentOutOfRangeException(nameof(column), "Fixed-length byte array length must be positive.");
            if (logical is not (null or NoneLogicalType or NullLogicalType))
                throw new ArgumentException("Length can only be set for fixed-length columns.");
            Physical = 6;
            Length = column.Length;
        }
        if (logical is NoneLogicalType)
        {
            if (Logical >= 3)
                throw new NotSupportedException("Removing the logical annotation for this type is not supported.");
            Logical = 0;
        }
        else if (logical is NullLogicalType && (
            Type == typeof(bool) || Type == typeof(int) || Type == typeof(long) ||
            Type == typeof(float) || Type == typeof(double) || Type == typeof(string) ||
            Type == typeof(byte[]) || Type == typeof(ByteArray) || Type == typeof(FixedLenByteArray)))
        {
            Logical = 13;
            BitWidth = 0;
            Signed = false;
        }
        else if (logical is IntervalLogicalType && (Type == typeof(byte[]) || Type == typeof(FixedLenByteArray)))
        {
            if (column.Length is not (-1 or 12))
                throw new ArgumentException("Interval requires length 12.");
            Physical = 6;
            Logical = 12;
            Length = 12;
        }
        else if (logical is TimestampLogicalType timestamp && (Type == typeof(DateTime) || Type == typeof(DateTimeNanos)))
        { Unit = timestamp.TimeUnit; Adjusted = timestamp.IsAdjustedToUtc; }
        else if (logical is DateLogicalType && (Type == typeof(DateOnly) || Type == typeof(Date) || Type == typeof(DateTime)))
        {
            Physical = 1;
            Logical = 7;
            Unit = TimeUnit.Unknown;
            Adjusted = false;
        }
        else if (logical is TimeLogicalType time && Logical == 6)
        { Unit = time.TimeUnit; Adjusted = time.IsAdjustedToUtc; Physical = Unit == TimeUnit.Millis ? 1u : 2u; }
        else if (logical is IntLogicalType integer && Logical == 1)
        {
            if (integer.BitWidth != BitWidth || integer.IsSigned != Signed) throw new NotSupportedException("Integer overrides must match the managed integer type.");
        }
        else if (logical is EnumLogicalType && (Type == typeof(byte[]) || Type == typeof(ByteArray) || Type == typeof(string)) && Physical == 5) Logical = 8;
        else if (logical is JsonLogicalType && (Type == typeof(byte[]) || Type == typeof(ByteArray) || Type == typeof(string)) && Physical == 5) Logical = 9;
        else if (logical is BsonLogicalType && (Type == typeof(byte[]) || Type == typeof(ByteArray) || Type == typeof(string)) && Physical == 5) Logical = 10;
        else if (logical is GeometryLogicalType geometry && (Type == typeof(byte[]) || Type == typeof(ByteArray)) && Physical == 5)
        {
            Logical = 14;
            Crs = geometry.Crs;
        }
        else if (logical is GeographyLogicalType geography && (Type == typeof(byte[]) || Type == typeof(ByteArray)) && Physical == 5)
        {
            Logical = 15;
            Crs = geography.Crs;
            Algorithm = geography.Algorithm;
        }
        else if (logical != null && !(
            logical is DecimalLogicalType && Type == typeof(decimal) ||
            logical is StringLogicalType && Type == typeof(string) ||
            logical is UuidLogicalType && Type == typeof(Guid) ||
            logical is Float16LogicalType && Type == typeof(Half)))
            throw new NotSupportedException($"Logical override {logical.GetType().Name} is not supported for {Type}.");

        ValidateTemporalType(Type);
    }

    internal ColumnDescriptor(JsonElement column)
    {
        Name = column.GetProperty("name").GetString() ?? throw new ParquetException("Schema column has no name.");
        FieldId = column.TryGetProperty("fieldId", out var fieldId) ? fieldId.GetInt32() : -1;
        var path = column.GetProperty("path");
        _path = new string[path.GetArrayLength()];
        var pathIndex = 0;
        foreach (var part in path.EnumerateArray())
            _path[pathIndex++] = part.GetString() ?? string.Empty;
        Type = typeof(object);
        Nullable = column.GetProperty("maxDefinitionLevel").GetInt16() > 0;
        Physical = column.GetProperty("physicalType").GetString() switch
        {
            "BOOLEAN" => 0,
            "INT32" => 1,
            "INT64" => 2,
            "FLOAT" => 3,
            "DOUBLE" => 4,
            "BYTE_ARRAY" => 5,
            "FIXED_LEN_BYTE_ARRAY" => 6,
            "INT96" => 7,
            _ => throw new ParquetException("Reader returned an unsupported physical type.")
        };
        Length = column.GetProperty("typeLength").GetInt32();
        Precision = column.GetProperty("precision").GetInt32();
        Scale = column.GetProperty("scale").GetInt32();
        Logical = column.GetProperty("logicalType").GetString() switch
        {
            "integer" => 1,
            "string" => 2,
            "decimal" => 3,
            "uuid" => 4,
            "timestamp" => 5,
            "time" => 6,
            "date" => 7,
            "enum" => 8,
            "json" => 9,
            "bson" => 10,
            "float16" => 11,
            "interval" => 12,
            "null" => 13,
            "geometry" => 14,
            "geography" => 15,
            "unsupported" => uint.MaxValue,
            _ => 0
        };
        BitWidth = column.GetProperty("bitWidth").GetInt32();
        Signed = column.GetProperty("isSigned").GetBoolean();
        var unit = column.GetProperty("unit").GetString();
        Unit = unit?.Contains("MILLI", StringComparison.OrdinalIgnoreCase) == true ? TimeUnit.Millis
            : unit?.Contains("MICRO", StringComparison.OrdinalIgnoreCase) == true ? TimeUnit.Micros
            : unit?.Contains("NANO", StringComparison.OrdinalIgnoreCase) == true ? TimeUnit.Nanos
            : TimeUnit.Unknown;
        Adjusted = column.GetProperty("adjusted").GetBoolean();
        Crs = column.TryGetProperty("crs", out var crs) && crs.ValueKind == JsonValueKind.String
            ? crs.GetString()
            : null;
        Algorithm = column.TryGetProperty("algorithm", out var algorithm) && algorithm.ValueKind == JsonValueKind.String
            ? algorithm.GetString()?.ToUpperInvariant() switch
            {
                "VINCENTY" => EdgeInterpolationAlgorithm.Vincenty,
                "THOMAS" => EdgeInterpolationAlgorithm.Thomas,
                "ANDOYER" => EdgeInterpolationAlgorithm.Andoyer,
                "KARNEY" => EdgeInterpolationAlgorithm.Karney,
                _ => EdgeInterpolationAlgorithm.Spherical
            }
            : EdgeInterpolationAlgorithm.Spherical;
        ColumnOrder = column.TryGetProperty("columnOrder", out var columnOrder)
            ? columnOrder.GetString() switch
            {
                "IEEE_754_TOTAL_ORDER" => ParquetSharpRust.ColumnOrder.Ieee754TotalOrder,
                "UNDEFINED" => ParquetSharpRust.ColumnOrder.Undefined,
                _ => ParquetSharpRust.ColumnOrder.TypeDefinedOrder
            }
            : ParquetSharpRust.ColumnOrder.TypeDefinedOrder;
        _maxDefinitionLevel = column.GetProperty("maxDefinitionLevel").GetInt16();
        _maxRepetitionLevel = column.GetProperty("maxRepetitionLevel").GetInt16();
    }

    public string Name { get; }
    internal int FieldId { get; }
    public ColumnPath Path => SchemaNode?.Parent != null ? SchemaNode.Path : new ColumnPath(_path);
    public short MaxDefinitionLevel => _maxDefinitionLevel ?? GetDefinitionLevel();
    public short MaxRepetitionLevel => _maxRepetitionLevel ?? GetRepetitionLevel();
    public int TypeLength => Length;
    public int TypePrecision => Logical == 3 ? Precision : -1;
    public int TypeScale => Logical == 3 ? Scale : -1;
    public SortOrder SortOrder => Logical is 12 or 13 or 14 or 15 ? SortOrder.Unknown
        : Logical is 3 or 11 ? SortOrder.Signed
        : Physical == 5 || Physical == 6 || Logical == 1 && !Signed ? SortOrder.Unsigned : SortOrder.Signed;
    public ColumnOrder ColumnOrder { get; } = ParquetSharpRust.ColumnOrder.TypeDefinedOrder;
    public Schema.Node SchemaNode { get; internal set; } = null!;
    public (Type physicalType, Type logicalType, Type elementType) GetSystemTypes(LogicalTypeFactory typeFactory, Type? columnLogicalTypeOverride) =>
        GetSystemTypes(typeFactory, columnLogicalTypeOverride, false);

    [UnconditionalSuppressMessage("AOT", "IL3050:Calling members annotated with 'RequiresDynamicCodeAttribute' may break functionality when AOT compiling.",
        Justification = "Flat scalar types are resolved statically via GetNullableValueType; dynamic array/Nested<T> construction is only reached for nested schemas.")]
    public (Type physicalType, Type logicalType, Type elementType) GetSystemTypes(
        LogicalTypeFactory typeFactory, Type? columnLogicalTypeOverride, bool useNesting)
    {
        if (typeFactory == null) throw new ArgumentNullException(nameof(typeFactory));
        EnsureSupportedNesting();
        var (first, second) = typeFactory.GetSystemTypes(this, columnLogicalTypeOverride);
        var (physicalType, logicalType) = NormalizeSystemTypes(first, second, PhysicalType);
        var elementType = System.Nullable.GetUnderlyingType(logicalType) ?? logicalType;
        for (Schema.Node? node = SchemaNode; node?.Parent != null; node = node.Parent)
        {
            if (node.Repetition == Repetition.Repeated)
            {
                elementType = elementType.MakeArrayType();
                node = node.Parent;
                continue;
            }
            if (node is GroupNode && useNesting)
                elementType = typeof(Nested<>).MakeGenericType(elementType);
            if (node.Repetition == Repetition.Optional && elementType.IsValueType
                && System.Nullable.GetUnderlyingType(elementType) == null)
                elementType = GetNullableValueType(elementType);
        }
        return (physicalType, logicalType, elementType);
    }

    [UnconditionalSuppressMessage("AOT", "IL3050:Calling members annotated with 'RequiresDynamicCodeAttribute' may break functionality when AOT compiling.",
        Justification = "All standard Parquet scalar value types are handled by the static switch; MakeGenericType is only a fallback for custom struct types.")]
    internal static Type GetNullableValueType(Type valueType)
    {
        if (valueType == typeof(bool)) return typeof(bool?);
        if (valueType == typeof(sbyte)) return typeof(sbyte?);
        if (valueType == typeof(byte)) return typeof(byte?);
        if (valueType == typeof(short)) return typeof(short?);
        if (valueType == typeof(ushort)) return typeof(ushort?);
        if (valueType == typeof(int)) return typeof(int?);
        if (valueType == typeof(uint)) return typeof(uint?);
        if (valueType == typeof(long)) return typeof(long?);
        if (valueType == typeof(ulong)) return typeof(ulong?);
        if (valueType == typeof(Int96)) return typeof(Int96?);
        if (valueType == typeof(float)) return typeof(float?);
        if (valueType == typeof(double)) return typeof(double?);
        if (valueType == typeof(Half)) return typeof(Half?);
        if (valueType == typeof(decimal)) return typeof(decimal?);
        if (valueType == typeof(Guid)) return typeof(Guid?);
        if (valueType == typeof(Date)) return typeof(Date?);
        if (valueType == typeof(DateTime)) return typeof(DateTime?);
        if (valueType == typeof(DateTimeNanos)) return typeof(DateTimeNanos?);
        if (valueType == typeof(TimeSpan)) return typeof(TimeSpan?);
        if (valueType == typeof(TimeSpanNanos)) return typeof(TimeSpanNanos?);
        if (valueType == typeof(DateOnly)) return typeof(DateOnly?);
        if (valueType == typeof(TimeOnly)) return typeof(TimeOnly?);
        if (valueType == typeof(ByteArray)) return typeof(ByteArray?);
        if (valueType == typeof(FixedLenByteArray)) return typeof(FixedLenByteArray?);
        return typeof(Nullable<>).MakeGenericType(valueType);
    }

    private static (Type physicalType, Type logicalType) NormalizeSystemTypes(
        Type first, Type second, PhysicalType physicalType)
    {
        if (first == second) return (first, second);
        if (IsPhysicalCandidate(first, second, physicalType) && !IsPhysicalCandidate(second, first, physicalType))
            return (first, second);
        return (second, first);
    }

    private static bool IsPhysicalCandidate(Type candidate, Type other, PhysicalType physicalType) =>
        physicalType switch
        {
            PhysicalType.Boolean => candidate == typeof(bool),
            PhysicalType.Int32 => candidate == typeof(int),
            PhysicalType.Int64 => candidate == typeof(long),
            PhysicalType.Int96 => candidate == typeof(Int96),
            PhysicalType.Float => candidate == typeof(float),
            PhysicalType.Double => candidate == typeof(double),
            PhysicalType.ByteArray => candidate == typeof(ByteArray)
                || (candidate == typeof(byte[]) && other != typeof(ByteArray)),
            PhysicalType.FixedLenByteArray => candidate == typeof(FixedLenByteArray)
                || (candidate == typeof(byte[]) && other != typeof(FixedLenByteArray)),
            _ => false
        };

    internal void EnsureSupportedNesting()
    {
        if (SchemaNode?.Repetition == Repetition.Repeated)
            throw new NotSupportedException("Legacy repeated primitive leaves are not supported.");
        for (var parent = SchemaNode?.Parent; parent?.Parent != null; parent = parent.Parent)
        {
            if (parent.LogicalType is ListLogicalType or MapLogicalType)
            {
                if (parent is not GroupNode group || parent.Repetition == Repetition.Repeated || group.FieldCount != 1
                    || group.Field(0) is not GroupNode repeated || repeated.Repetition != Repetition.Repeated)
                    throw new NotSupportedException("Only canonical three-level LIST and MAP schemas are supported.");
                if (parent.LogicalType is ListLogicalType && repeated.FieldCount != 1
                    || parent.LogicalType is MapLogicalType && (repeated.FieldCount != 2
                        || repeated.Field(0).Name != "key" || repeated.Field(0).Repetition != Repetition.Required
                        || repeated.Field(1).Name != "value"))
                    throw new NotSupportedException("Invalid canonical LIST or MAP children.");
            }
            else if (parent.LogicalType is VariantLogicalType)
            {
                ValidateVariantGroup(parent as GroupNode);
            }
            else if (parent.LogicalType is FileLogicalType)
            {
                ValidateFileGroup(parent as GroupNode);
            }
            else if (parent.LogicalType is not NoneLogicalType
                || parent.Repetition == Repetition.Repeated
                    && parent.Parent?.LogicalType is not (ListLogicalType or MapLogicalType))
                throw new NotSupportedException("Repeated groups must be children of canonical LIST or MAP groups.");
        }
    }

    internal static void ValidateFileGroup(GroupNode? group)
    {
        if (group == null || group.Repetition == Repetition.Repeated || group.LogicalType is not FileLogicalType)
            throw new NotSupportedException("File logical type requires a non-repeated group node.");
        if (group.FieldCount == 0)
            throw new ArgumentException($"Group '{group.Name}' must contain fields.");
        for (var i = 0; i < group.FieldCount; ++i)
        {
            var field = group.Field(i);
            if (field is not PrimitiveNode primitive)
                throw new NotSupportedException($"FILE type field '{field.Name}' in group '{group.Name}' must be a primitive type.");
            if (primitive.Repetition != Repetition.Optional)
                throw new NotSupportedException($"FILE type field '{field.Name}' must be OPTIONAL in group '{group.Name}'.");
            switch (primitive.Name)
            {
                case "uri":
                case "content_type":
                case "checksum":
                    if (primitive.PhysicalType != PhysicalType.ByteArray || primitive.LogicalType is not StringLogicalType)
                        throw new NotSupportedException($"FILE type field '{primitive.Name}' in group '{group.Name}' must be a STRING-annotated BYTE_ARRAY.");
                    break;
                case "offset":
                case "size":
                    if (primitive.PhysicalType != PhysicalType.Int64 || primitive.LogicalType is not NoneLogicalType)
                        throw new NotSupportedException($"FILE type field '{primitive.Name}' in group '{group.Name}' must be an unannotated INT64.");
                    break;
                case "inline":
                    if (primitive.PhysicalType != PhysicalType.ByteArray || primitive.LogicalType is not NoneLogicalType)
                        throw new NotSupportedException($"FILE type field '{primitive.Name}' in group '{group.Name}' must be an unannotated BYTE_ARRAY.");
                    break;
                default:
                    throw new NotSupportedException(
                        $"FILE type group '{group.Name}' contains unrecognized field '{primitive.Name}'. Valid fields are: uri, offset, size, content_type, checksum, inline.");
            }
        }
    }

    internal static void ValidateVariantGroup(GroupNode? group)
    {
        if (group == null || group.Repetition == Repetition.Repeated || group.LogicalType is not VariantLogicalType)
            throw new NotSupportedException("Variant logical type requires a non-repeated group node.");
        ValidateVariantFields(group, requireMetadata: true);
    }

    private static void ValidateVariantFields(GroupNode parent, bool requireMetadata)
    {
        PrimitiveNode? metadataField = null;
        PrimitiveNode? valueField = null;
        Node? typedValueField = null;

        for (var i = 0; i < parent.FieldCount; ++i)
        {
            var field = parent.Field(i);
            switch (field.Name)
            {
                case "metadata" when requireMetadata && metadataField == null:
                    if (field is not PrimitiveNode metaPrimitive || metaPrimitive.Repetition != Repetition.Required
                        || metaPrimitive.PhysicalType != PhysicalType.ByteArray || metaPrimitive.LogicalType is not NoneLogicalType)
                        throw new NotSupportedException($"Variant 'metadata' field in '{parent.Name}' must be a required unannotated BYTE_ARRAY.");
                    metadataField = metaPrimitive;
                    break;
                case "value" when valueField == null:
                    if (field is not PrimitiveNode valPrimitive || valPrimitive.Repetition == Repetition.Repeated
                        || valPrimitive.PhysicalType != PhysicalType.ByteArray || valPrimitive.LogicalType is not NoneLogicalType)
                        throw new NotSupportedException($"Variant 'value' field in '{parent.Name}' must be a non-repeated unannotated BYTE_ARRAY.");
                    valueField = valPrimitive;
                    break;
                case "typed_value" when typedValueField == null:
                    if (field.Repetition == Repetition.Repeated)
                        throw new NotSupportedException($"Variant 'typed_value' field in '{parent.Name}' must not be repeated.");
                    typedValueField = field;
                    break;
                default:
                    throw new NotSupportedException($"Unexpected field '{field.Name}' in Variant group '{parent.Name}'.");
            }
        }

        if (requireMetadata && metadataField == null)
            throw new NotSupportedException($"Variant group '{parent.Name}' is missing required 'metadata' field.");
        if (valueField == null && typedValueField == null)
            throw new NotSupportedException($"Variant group '{parent.Name}' must contain 'value' and/or 'typed_value'.");
        if (valueField != null && typedValueField != null
            && (valueField.Repetition != Repetition.Optional || typedValueField.Repetition != Repetition.Optional))
            throw new NotSupportedException($"Variant group '{parent.Name}' must make both 'value' and 'typed_value' optional when both are present.");
        if (typedValueField != null)
            ValidateShreddedTypedValue(typedValueField, parent.Name);
    }

    private static void ValidateShreddedTypedValue(Node typedValue, string parentName)
    {
        if (typedValue is PrimitiveNode primitive)
        {
            if (primitive.LogicalType is Float16LogicalType or IntervalLogicalType or EnumLogicalType or JsonLogicalType or BsonLogicalType or NullLogicalType or GeometryLogicalType or GeographyLogicalType
                || primitive.PhysicalType == PhysicalType.Int96
                || primitive.PhysicalType == PhysicalType.FixedLenByteArray && primitive.LogicalType is NoneLogicalType)
                throw new NotSupportedException($"Unsupported primitive type for Variant 'typed_value' in '{parentName}'.");
            return;
        }
        if (typedValue is GroupNode group)
        {
            if (group.LogicalType is ListLogicalType)
            {
                if (group.FieldCount != 1 || group.Field(0) is not GroupNode listGroup
                    || listGroup.Repetition != Repetition.Repeated || listGroup.LogicalType is not NoneLogicalType
                    || listGroup.FieldCount != 1 || listGroup.Field(0) is not GroupNode elementGroup
                    || elementGroup.Repetition != Repetition.Required || elementGroup.LogicalType is not NoneLogicalType)
                    throw new NotSupportedException($"Variant shredded array 'typed_value' in '{parentName}' must be a canonical 3-level LIST of required element groups.");
                ValidateVariantFields(elementGroup, requireMetadata: false);
                return;
            }
            if (group.LogicalType is NoneLogicalType)
            {
                if (group.FieldCount == 0)
                    throw new NotSupportedException($"Variant shredded object 'typed_value' in '{parentName}' must contain at least one field.");
                for (var i = 0; i < group.FieldCount; ++i)
                {
                    if (group.Field(i) is not GroupNode fieldGroup
                        || fieldGroup.Repetition != Repetition.Required || fieldGroup.LogicalType is not NoneLogicalType)
                        throw new NotSupportedException($"Variant shredded object field in '{parentName}' must be a required unannotated group.");
                    ValidateVariantFields(fieldGroup, requireMetadata: false);
                }
                return;
            }
        }
        throw new NotSupportedException($"Variant 'typed_value' in '{parentName}' must be a supported primitive, shredded object group, or shredded LIST group.");
    }

    internal bool HasOptionalGroups
    {
        get
        {
            for (var parent = SchemaNode?.Parent; parent?.Parent != null; parent = parent.Parent)
                if (parent.Repetition == Repetition.Optional && parent.LogicalType is NoneLogicalType or VariantLogicalType or FileLogicalType)
                    return true;
            return false;
        }
    }

    private short GetDefinitionLevel()
    {
        if (SchemaNode == null) return Nullable ? (short)1 : (short)0;
        short level = 0;
        for (Schema.Node? node = SchemaNode; node?.Parent != null; node = node.Parent)
            if (node.Repetition != Repetition.Required) level = checked((short)(level + 1));
        return level;
    }

    private short GetRepetitionLevel()
    {
        short level = 0;
        for (Schema.Node? node = SchemaNode; node?.Parent != null; node = node.Parent)
            if (node.Repetition == Repetition.Repeated) level = checked((short)(level + 1));
        return level;
    }

    internal void ValidateTemporalType(Type type)
    {
        while (true)
        {
            type = System.Nullable.GetUnderlyingType(type) ?? type;
            if (type.IsArray)
                type = type.GetElementType()!;
            else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nested<>))
                type = type.GetGenericArguments()[0];
            else
                break;
        }
        var nanos = Logical is 5 or 6 && Unit == TimeUnit.Nanos;
        if ((nanos && type != typeof(long) &&
             type != (Logical == 5 ? typeof(DateTimeNanos) : typeof(TimeSpanNanos))) ||
            (type == typeof(DateTimeNanos) && !(Logical == 5 && Unit == TimeUnit.Nanos)) ||
            (type == typeof(TimeSpanNanos) && !(Logical == 6 && Unit == TimeUnit.Nanos)))
            throw new NotSupportedException($"Logical type {type} cannot represent {LogicalType} without reinterpretation or precision loss.");
    }

    [RequiresDynamicCode("ColumnDescriptor.Apply dispatches via MakeGenericMethod over runtime schema types.")]
    public TReturn Apply<TReturn>(LogicalTypeFactory typeFactory, IColumnDescriptorVisitor<TReturn> visitor) =>
        Apply(typeFactory, null, false, visitor);

    [RequiresDynamicCode("ColumnDescriptor.Apply dispatches via MakeGenericMethod over runtime schema types.")]
    public TReturn Apply<TReturn>(
        LogicalTypeFactory typeFactory, Type? columnLogicalTypeOverride, IColumnDescriptorVisitor<TReturn> visitor) =>
        Apply(typeFactory, columnLogicalTypeOverride, false, visitor);

    [RequiresDynamicCode("ColumnDescriptor.Apply dispatches via MakeGenericMethod over runtime schema types.")]
    public TReturn Apply<TReturn>(
        LogicalTypeFactory typeFactory, Type? columnLogicalTypeOverride, bool useNesting,
        IColumnDescriptorVisitor<TReturn> visitor)
    {
        if (visitor == null) throw new ArgumentNullException(nameof(visitor));
        var (physicalType, logicalType, elementType) =
            GetSystemTypes(typeFactory, columnLogicalTypeOverride, useNesting);
        var method = typeof(IColumnDescriptorVisitor<TReturn>)
            .GetMethod(nameof(IColumnDescriptorVisitor<TReturn>.OnColumnDescriptor))!
            .MakeGenericMethod(physicalType, logicalType, elementType);
        try
        {
            return (TReturn)method.Invoke(visitor, null)!;
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    public PhysicalType PhysicalType => Physical switch
    {
        0 => PhysicalType.Boolean,
        1 => PhysicalType.Int32,
        2 => PhysicalType.Int64,
        3 => PhysicalType.Float,
        4 => PhysicalType.Double,
        5 => PhysicalType.ByteArray,
        6 => PhysicalType.FixedLenByteArray,
        7 => PhysicalType.Int96,
        _ => throw new InvalidOperationException("Unsupported physical type.")
    };
    public LogicalType LogicalType => Logical switch
    {
        0 => LogicalType.None(),
        1 => LogicalType.Int(BitWidth, Signed),
        2 => LogicalType.String(),
        3 => LogicalType.Decimal(Precision, Scale),
        4 => LogicalType.Uuid(),
        5 => LogicalType.Timestamp(Adjusted, Unit),
        6 => LogicalType.Time(Adjusted, Unit),
        7 => LogicalType.Date(),
        8 => LogicalType.Enum(),
        9 => LogicalType.Json(),
        10 => LogicalType.Bson(),
        11 => LogicalType.Float16(),
        12 => LogicalType.Interval(),
        13 => LogicalType.Null(),
        14 => LogicalType.Geometry(Crs),
        15 => LogicalType.Geography(Crs, Algorithm),
        _ => throw new InvalidOperationException("Unsupported logical type.")
    };

    internal Type Type { get; }
    internal bool Nullable { get; }
    internal uint Physical { get; }
    internal uint Logical { get; }
    internal int Length { get; }
    internal int Precision { get; }
    internal int Scale { get; }
    internal int BitWidth { get; }
    internal bool Signed { get; }
    internal TimeUnit Unit { get; }
    internal bool Adjusted { get; }
    internal string? Crs { get; }
    internal EdgeInterpolationAlgorithm Algorithm { get; }
    private readonly string[] _path = Array.Empty<string>();
    private short? _maxDefinitionLevel;
    private short? _maxRepetitionLevel;
}
