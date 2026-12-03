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
        if (!logicalSystemType.IsArray || logicalSystemType == typeof(byte[]))
        {
            var descriptor = new ColumnDescriptor(this);
            Length = descriptor.Length;
        }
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
        return CreateSchemaNode(typeFactory, LogicalSystemType, Name, LogicalTypeOverride, Length, FieldId);
    }

    private static Node CreateSchemaNode(
        LogicalTypeFactory typeFactory,
        Type logicalSystemType,
        string name,
        LogicalType? logicalTypeOverride,
        int length,
        int fieldId)
    {
        if (typeFactory.TryGetParquetTypes(logicalSystemType, out var entry))
        {
            var (logicalType, physicalType) = typeFactory.GetTypesOverride(
                logicalTypeOverride, entry.logicalType, entry.physicalType);
            if (logicalType is IntervalLogicalType)
            {
                physicalType = PhysicalType.FixedLenByteArray;
                if (length <= 0) length = 12;
            }
            else if (physicalType == PhysicalType.ByteArray && length > 0
                && logicalType is NoneLogicalType or NullLogicalType)
            {
                physicalType = PhysicalType.FixedLenByteArray;
            }
            var primitiveLength = physicalType == PhysicalType.FixedLenByteArray
                ? length > 0 ? length
                    : logicalType is UuidLogicalType ? 16
                    : logicalType is Float16LogicalType ? 2
                    : logicalType is IntervalLogicalType ? 12
                    : 0
                : 0;
            return new PrimitiveNode(
                name,
                entry.repetition,
                logicalType,
                physicalType,
                primitiveLength,
                fieldId);
        }

        var underlyingType = Nullable.GetUnderlyingType(logicalSystemType) ?? logicalSystemType;
        if (underlyingType == typeof(decimal) || underlyingType == typeof(ByteArray) || underlyingType == typeof(FixedLenByteArray))
        {
            var descriptor = new ColumnDescriptor(new Column(logicalSystemType, name, logicalTypeOverride, length, fieldId));
            var (logicalType, physicalType) = typeFactory.GetTypesOverride(
                logicalTypeOverride, descriptor.LogicalType, descriptor.PhysicalType);
            var repetition = descriptor.MaxDefinitionLevel == 0 ? Repetition.Required : Repetition.Optional;
            var primitiveLength = physicalType == PhysicalType.FixedLenByteArray ? descriptor.TypeLength : 0;
            return new PrimitiveNode(name, repetition, logicalType, physicalType, primitiveLength, fieldId);
        }

        if (logicalSystemType.IsArray && logicalSystemType != typeof(byte[]) && logicalSystemType.GetArrayRank() == 1)
        {
            using var item = CreateSchemaNode(typeFactory, logicalSystemType.GetElementType()!, "item", logicalTypeOverride, length, -1);
            using var list = new GroupNode("list", Repetition.Repeated, new[] { item });
            using var listLogicalType = LogicalType.List();
            return new GroupNode(name, Repetition.Optional, new[] { list }, listLogicalType, fieldId);
        }

        throw new ArgumentException($"unsupported logical type {logicalSystemType}");
    }

    public static GroupNode CreateSchemaNode(Column[] columns, string nodeName = "schema") =>
        CreateSchemaNode(columns, LogicalTypeFactory.Default, nodeName);

    public static GroupNode CreateSchemaNode(params ReadOnlySpan<Column> columns) =>
        CreateSchemaNode(columns, LogicalTypeFactory.Default, "schema");

    public static GroupNode CreateSchemaNode(ReadOnlySpan<Column> columns, string nodeName) =>
        CreateSchemaNode(columns, LogicalTypeFactory.Default, nodeName);

    public static GroupNode CreateSchemaNode(
        Column[] columns,
        LogicalTypeFactory logicalTypeFactory,
        string nodeName = "schema")
    {
        if (columns == null) throw new ArgumentNullException(nameof(columns));
        return CreateSchemaNode((ReadOnlySpan<Column>)columns, logicalTypeFactory, nodeName);
    }

    public static GroupNode CreateSchemaNode(
        ReadOnlySpan<Column> columns,
        LogicalTypeFactory logicalTypeFactory,
        string nodeName = "schema")
    {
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
