using System;

namespace ParquetSharpRust.Schema;

public sealed class PrimitiveNode : Node
{
    public PrimitiveNode(string name, Repetition repetition, LogicalType logicalType, PhysicalType physicalType, int primitiveLength)
        : this(name, repetition, logicalType, physicalType, primitiveLength, -1)
    {
    }

    public PrimitiveNode(string name, Repetition repetition, LogicalType logicalType, PhysicalType physicalType, int primitiveLength = -1, int fieldId = -1)
        : this(name, repetition, logicalType, physicalType, primitiveLength, fieldId, ColumnOrder.TypeDefinedOrder)
    {
    }

    public PrimitiveNode(
        string name,
        Repetition repetition,
        LogicalType logicalType,
        PhysicalType physicalType,
        int primitiveLength,
        int fieldId,
        ColumnOrder columnOrder)
        : base(name, repetition, logicalType, fieldId)
    {
        if (!Enum.IsDefined(physicalType) || physicalType == PhysicalType.Undefined)
            throw new ArgumentOutOfRangeException(nameof(physicalType));
        if (!Enum.IsDefined(columnOrder))
            throw new ArgumentOutOfRangeException(nameof(columnOrder));
        if (primitiveLength < -1) throw new ArgumentOutOfRangeException(nameof(primitiveLength));
        if (physicalType != PhysicalType.FixedLenByteArray && primitiveLength > 0)
            throw new ArgumentException("Primitive length is only valid for fixed-length byte arrays.", nameof(primitiveLength));
        if (physicalType == PhysicalType.FixedLenByteArray && primitiveLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(primitiveLength));
        PhysicalType = physicalType;
        TypeLength = physicalType == PhysicalType.FixedLenByteArray ? primitiveLength : -1;
        ColumnOrder = columnOrder;
    }

    public PhysicalType PhysicalType { get; }
    public int TypeLength { get; }
    public ColumnOrder ColumnOrder { get; }

    public override Node DeepClone() =>
        new PrimitiveNode(Name, Repetition, CloneLogicalType(LogicalType), PhysicalType,
            TypeLength < 0 ? 0 : TypeLength, FieldId, ColumnOrder);

    public override bool Equals(Node? other) =>
        other is PrimitiveNode primitive && BaseEquals(primitive) &&
        PhysicalType == primitive.PhysicalType && TypeLength == primitive.TypeLength &&
        ColumnOrder == primitive.ColumnOrder;

    public override string ToString() =>
        $"{Repetition.ToString().ToLowerInvariant()} {PhysicalType.ToString().ToUpperInvariant()} {Name}";
}
