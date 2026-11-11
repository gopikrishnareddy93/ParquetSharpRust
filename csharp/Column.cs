using System;
using System.Collections.Generic;
using ParquetSharpRust.Schema;

namespace ParquetSharpRust;

public class Column
{
    public Column(Type logicalSystemType, string name, LogicalType? logicalTypeOverride)
        : this(logicalSystemType, name, logicalTypeOverride, -1, -1) { }

    public Column(Type logicalSystemType, string name, LogicalType? logicalTypeOverride, int length)
        : this(logicalSystemType, name, logicalTypeOverride, length, -1) { }

    public Column(Type logicalSystemType, string name, LogicalType? logicalTypeOverride = null, int length = -1, int fieldId = -1)
    {
        LogicalSystemType = logicalSystemType ?? throw new ArgumentNullException(nameof(logicalSystemType));
        Name = name ?? throw new ArgumentNullException(nameof(name));
        if (name.Length == 0)
        {
            throw new ArgumentException("Column names must not be empty.", nameof(name));
        }
        if (fieldId < -1)
        {
            throw new ArgumentOutOfRangeException(nameof(fieldId));
        }
        FieldId = fieldId;
        LogicalTypeOverride = logicalTypeOverride;
        Length = length;
        var descriptor = new ColumnDescriptor(this);
        Length = descriptor.Length;
    }

    public readonly Type LogicalSystemType;
    public readonly string Name;
    public readonly int FieldId;
    public readonly LogicalType? LogicalTypeOverride;
    public readonly int Length;

    public Node CreateSchemaNode() => CreateSchemaNode(LogicalTypeFactory.Default);

    public Node CreateSchemaNode(LogicalTypeFactory typeFactory)
    {
        if (typeFactory == null) throw new ArgumentNullException(nameof(typeFactory));
        var descriptor = new ColumnDescriptor(this);
        var repetition = descriptor.MaxDefinitionLevel == 0 ? Repetition.Required : Repetition.Optional;
        var primitiveLength = descriptor.PhysicalType == PhysicalType.FixedLenByteArray
            ? descriptor.TypeLength
            : 0;
        return new PrimitiveNode(
            Name,
            repetition,
            descriptor.LogicalType,
            descriptor.PhysicalType,
            primitiveLength,
            FieldId);
    }

    public static GroupNode CreateSchemaNode(Column[] columns, string nodeName = "schema") =>
        CreateSchemaNode(columns, LogicalTypeFactory.Default, nodeName);

    public static GroupNode CreateSchemaNode(
        Column[] columns,
        LogicalTypeFactory logicalTypeFactory,
        string nodeName = "schema")
    {
        if (columns == null) throw new ArgumentNullException(nameof(columns));
        if (logicalTypeFactory == null) throw new ArgumentNullException(nameof(logicalTypeFactory));
        if (nodeName == null) throw new ArgumentNullException(nameof(nodeName));
        var fields = new List<Node>(columns.Length);
        foreach (var column in columns)
        {
            if (column == null) throw new ArgumentException("Columns must not contain null.", nameof(columns));
            fields.Add(column.CreateSchemaNode(logicalTypeFactory));
        }
        return new GroupNode(nodeName, Repetition.Required, fields, LogicalType.None());
    }
}

public sealed class Column<TLogicalType> : Column
{
    public Column(string name, LogicalType? logicalTypeOverride) : base(typeof(TLogicalType), name, logicalTypeOverride) { }

    public Column(string name, LogicalType? logicalTypeOverride = null, int fieldId = -1)
        : base(typeof(TLogicalType), name, logicalTypeOverride, fieldId: fieldId)
    {
    }
}
