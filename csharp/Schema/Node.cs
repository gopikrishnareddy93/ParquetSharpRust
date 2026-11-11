using System;

namespace ParquetSharpRust.Schema;

public abstract class Node : IDisposable, IEquatable<Node>
{
    protected Node(string name, Repetition repetition, LogicalType logicalType, int fieldId)
    {
        Name = ColumnPath.Validate(name, nameof(name));
        if (name.Length == 0) throw new ArgumentException("Node names must not be empty.", nameof(name));
        if (fieldId < -1) throw new ArgumentOutOfRangeException(nameof(fieldId));
        if (!Enum.IsDefined(repetition)) throw new ArgumentOutOfRangeException(nameof(repetition));
        Repetition = repetition;
        LogicalType = logicalType ?? throw new ArgumentNullException(nameof(logicalType));
        FieldId = fieldId;
    }

    public string Name { get; }
    public Repetition Repetition { get; }
    public LogicalType LogicalType { get; }
    public int FieldId { get; }
    public ConvertedType ConvertedType => LogicalType switch
    {
        StringLogicalType => ConvertedType.UTF8,
        DecimalLogicalType => ConvertedType.Decimal,
        DateLogicalType => ConvertedType.Date,
        TimestampLogicalType { TimeUnit: TimeUnit.Millis } => ConvertedType.TimestampMillis,
        TimestampLogicalType { TimeUnit: TimeUnit.Micros } => ConvertedType.TimestampMicros,
        TimeLogicalType { TimeUnit: TimeUnit.Millis } => ConvertedType.TimeMillis,
        TimeLogicalType { TimeUnit: TimeUnit.Micros } => ConvertedType.TimeMicros,
        IntLogicalType integer => IntegerConvertedType(integer.BitWidth, integer.IsSigned),
        EnumLogicalType => ConvertedType.Enum,
        JsonLogicalType => ConvertedType.Json,
        BsonLogicalType => ConvertedType.Bson,
        IntervalLogicalType => ConvertedType.Interval,
        ListLogicalType => ConvertedType.List,
        MapLogicalType => ConvertedType.Map,
        NullLogicalType => ConvertedType.NA,
        _ => ConvertedType.None
    };
    public NodeType NodeType => this is PrimitiveNode ? NodeType.Primitive : NodeType.Group;
    public Node? Parent { get; private set; }
    public ColumnPath Path
    {
        get
        {
            if (Parent == null) return new ColumnPath(Array.Empty<string>());
            return Parent.Parent == null
                ? new ColumnPath(new[] { Name })
                : Parent.Path.Extend(Name);
        }
    }

    public abstract Node DeepClone();
    public abstract bool Equals(Node? other);
    public override bool Equals(object? obj) => obj is Node other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Name, Repetition, LogicalType.Type, FieldId, NodeType);
    public void Dispose() => LogicalType.Dispose();

    internal void SetParent(Node parent)
    {
        if (Parent != null) throw new ArgumentException($"Node '{Name}' already belongs to a parent.", nameof(parent));
        Parent = parent;
    }

    protected static LogicalType CloneLogicalType(LogicalType type) => type switch
    {
        DecimalLogicalType number => LogicalType.Decimal(number.Precision, number.Scale),
        IntLogicalType integer => LogicalType.Int(integer.BitWidth, integer.IsSigned),
        TimestampLogicalType timestamp => LogicalType.Timestamp(
            timestamp.IsAdjustedToUtc, timestamp.TimeUnit, timestamp.ForceSetConvertedType),
        TimeLogicalType time => LogicalType.Time(time.IsAdjustedToUtc, time.TimeUnit),
        DateLogicalType => LogicalType.Date(),
        StringLogicalType => LogicalType.String(),
        UuidLogicalType => LogicalType.Uuid(),
        EnumLogicalType => LogicalType.Enum(),
        JsonLogicalType => LogicalType.Json(),
        BsonLogicalType => LogicalType.Bson(),
        Float16LogicalType => LogicalType.Float16(),
        IntervalLogicalType => LogicalType.Interval(),
        ListLogicalType => LogicalType.List(),
        MapLogicalType => LogicalType.Map(),
        NullLogicalType => LogicalType.Null(),
        VariantLogicalType variant => LogicalType.Variant(variant.SpecificationVersion),
        _ => LogicalType.None()
    };

    protected bool BaseEquals(Node other) =>
        Name == other.Name && Repetition == other.Repetition && FieldId == other.FieldId &&
        LogicalType.Equals(other.LogicalType);

    private static ConvertedType IntegerConvertedType(int bitWidth, bool isSigned) => (bitWidth, isSigned) switch
    {
        (8, true) => ConvertedType.Int8,
        (16, true) => ConvertedType.Int16,
        (32, true) => ConvertedType.Int32,
        (64, true) => ConvertedType.Int64,
        (8, false) => ConvertedType.UInt8,
        (16, false) => ConvertedType.UInt16,
        (32, false) => ConvertedType.UInt32,
        (64, false) => ConvertedType.UInt64,
        _ => ConvertedType.None
    };
}
