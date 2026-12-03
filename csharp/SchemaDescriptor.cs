using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using ParquetSharpRust.Schema;

namespace ParquetSharpRust;

public sealed class SchemaDescriptor
{
    internal SchemaDescriptor(Column[] columns, bool storeDecimalAsInteger = false)
    {
        _columns = new ColumnDescriptor[columns.Length];
        for (var index = 0; index < columns.Length; ++index)
            _columns[index] = new ColumnDescriptor(columns[index], storeDecimalAsInteger);
        _schemaRoot = CreateRoot(_columns, Name);
    }

    internal SchemaDescriptor(GroupNode schema)
    {
        if (schema == null) throw new ArgumentNullException(nameof(schema));
        _schemaRoot = (GroupNode)schema.DeepClone();
        Name = _schemaRoot.Name;
        var columns = new List<ColumnDescriptor>();
        AddColumns(_schemaRoot, columns);
        if (columns.Count == 0) throw new ArgumentException("At least one primitive leaf is required.", nameof(schema));
        _columns = columns.ToArray();
    }

    internal SchemaDescriptor(JsonElement[] columns, string name, JsonElement tree)
    {
        Name = name;
        _columns = new ColumnDescriptor[columns.Length];
        for (var index = 0; index < columns.Length; ++index)
            _columns[index] = new ColumnDescriptor(columns[index]);
        _schemaRoot = (GroupNode)ReadNode(tree, _columns);
    }

    public string Name { get; } = "schema";
    public int NumColumns => _columns.Length;
    public GroupNode GroupNode => _schemaRoot;
    public Node SchemaRoot => _schemaRoot;

    public ColumnDescriptor Column(int i)
    {
        if ((uint)i >= (uint)_columns.Length) throw new ArgumentOutOfRangeException(nameof(i));
        return _columns[i];
    }

    public int ColumnIndex(string path)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        for (var index = 0; index < _columns.Length; ++index)
        {
            if (string.Equals(_columns[index].Path.ToDotString(), path, StringComparison.Ordinal)) return index;
        }
        return -1;
    }

    public int ColumnIndex(Node node)
    {
        if (node == null) throw new ArgumentNullException(nameof(node));
        for (var index = 0; index < _columns.Length; ++index)
            if (ReferenceEquals(_columns[index].SchemaNode, node)) return index;
        return -1;
    }

    public Node ColumnRoot(int i)
    {
        if ((uint)i >= (uint)_columns.Length) throw new ArgumentOutOfRangeException(nameof(i));
        Node root = _columns[i].SchemaNode;
        while (root.Parent != null && !ReferenceEquals(root.Parent, _schemaRoot)) root = root.Parent;
        return root;
    }

    internal Column[] CreateColumns()
    {
        var columns = new Column[_columns.Length];
        for (var index = 0; index < columns.Length; ++index)
        {
            var descriptor = _columns[index];
            var type = descriptor.Nullable && descriptor.Type.IsValueType
                ? ColumnDescriptor.GetNullableValueType(descriptor.Type)
                : descriptor.Type;
            columns[index] = new Column(type, descriptor.Name, descriptor.LogicalType,
                descriptor.TypeLength, descriptor.FieldId);
        }
        return columns;
    }

    internal bool RequiresSchemaJson
    {
        get
        {
            if (Name != "schema" || _schemaRoot.FieldId >= 0 || _schemaRoot.Repetition != Repetition.Required
                || _schemaRoot.LogicalType is not NoneLogicalType)
            {
                return true;
            }
            foreach (var childField in _schemaRoot.Fields)
            {
                if (childField is not PrimitiveNode primitive || childField.Repetition == Repetition.Repeated)
                    return true;
                if (primitive.LogicalType is GeometryLogicalType { Crs: { Length: > 0 } }
                    or GeographyLogicalType { Crs: { Length: > 0 } })
                    return true;
            }
            return false;
        }
    }

    internal byte[] ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            var index = 0;
            WriteNode(writer, _schemaRoot, ref index);
        }
        return stream.ToArray();
    }

    private static void WriteNode(Utf8JsonWriter writer, Node node, ref int index)
    {
        writer.WriteStartObject();
        writer.WriteString("name", node.Name);
        writer.WriteNumber("repetition", (int)node.Repetition);
        writer.WriteNumber("fieldId", node.FieldId);
        if (node is GroupNode group)
        {
            writer.WriteString("logicalType", group.LogicalType is ListLogicalType ? "list"
                : group.LogicalType is MapLogicalType ? "map"
                : group.LogicalType is VariantLogicalType ? "variant"
                : group.LogicalType is FileLogicalType ? "file" : "none");
            if (group.LogicalType is VariantLogicalType variant)
                writer.WriteNumber("specificationVersion", variant.SpecificationVersion);
            writer.WriteStartArray("children");
            foreach (var field in group.Fields) WriteNode(writer, field, ref index);
            writer.WriteEndArray();
        }
        else
        {
            writer.WriteNumber("columnIndex", index++);
            var crs = node.LogicalType switch
            {
                GeometryLogicalType g => g.Crs,
                GeographyLogicalType g => g.Crs,
                _ => null
            };
            if (!string.IsNullOrEmpty(crs))
                writer.WriteString("crs", crs);
        }
        writer.WriteEndObject();
    }

    private static Node ReadNode(JsonElement node, ColumnDescriptor[] columns)
    {
        var name = node.GetProperty("name").GetString() ?? throw new ParquetException("Schema node has no name.");
        var repetition = (Repetition)node.GetProperty("repetition").GetInt32();
        var fieldId = node.GetProperty("fieldId").GetInt32();
        if (node.TryGetProperty("children", out var children))
        {
            var fields = new Node[children.GetArrayLength()];
            var index = 0;
            foreach (var child in children.EnumerateArray()) fields[index++] = ReadNode(child, columns);
            var logicalType = node.GetProperty("logicalType").GetString() switch
            {
                "none" => LogicalType.None(),
                "list" => LogicalType.List(),
                "map" => LogicalType.Map(),
                "file" => LogicalType.File(),
                "variant" => LogicalType.Variant(
                    node.TryGetProperty("specificationVersion", out var version) && version.ValueKind == JsonValueKind.Number
                        ? version.GetSByte()
                        : VariantLogicalType.DefaultSpecificationVersion),
                var type => throw new NotSupportedException($"Unsupported schema group annotation '{type}'.")
            };
            return new GroupNode(name, repetition, fields, logicalType, fieldId);
        }
        var descriptor = columns[node.GetProperty("columnIndex").GetInt32()];
        return descriptor.SchemaNode = new PrimitiveNode(name, repetition, descriptor.LogicalType,
            descriptor.PhysicalType, Math.Max(descriptor.TypeLength, 0), fieldId, descriptor.ColumnOrder);
    }

    private static void AddColumns(GroupNode group, List<ColumnDescriptor> columns)
    {
        if (group.Parent == null && (group.Repetition != Repetition.Required || group.LogicalType is not NoneLogicalType))
            throw new NotSupportedException("The schema root must be required and unannotated.");
        if (group.FieldCount == 0) throw new ArgumentException($"Group '{group.Name}' must contain fields.");
        if (group.LogicalType is VariantLogicalType)
            ColumnDescriptor.ValidateVariantGroup(group);
        else if (group.LogicalType is FileLogicalType)
            ColumnDescriptor.ValidateFileGroup(group);
        foreach (var field in group.Fields)
        {
            if (field is GroupNode child) AddColumns(child, columns);
            else if (field is PrimitiveNode primitive)
            {
                var descriptor = new ColumnDescriptor(primitive);
                descriptor.EnsureSupportedNesting();
                columns.Add(descriptor);
            }
            else throw new NotSupportedException($"Unsupported schema node {field.GetType()}.");
        }
    }

    private static GroupNode CreateRoot(ColumnDescriptor[] columns, string name)
    {
        var fields = new Node[columns.Length];
        for (var index = 0; index < columns.Length; ++index)
        {
            var descriptor = columns[index];
            fields[index] = descriptor.SchemaNode = new PrimitiveNode(
                descriptor.Name, descriptor.MaxDefinitionLevel == 0 ? Repetition.Required : Repetition.Optional,
                descriptor.LogicalType, descriptor.PhysicalType, descriptor.TypeLength > 0 ? descriptor.TypeLength : 0, descriptor.FieldId);
        }
        return new GroupNode(name, Repetition.Required, fields, LogicalType.None());
    }

    private readonly ColumnDescriptor[] _columns;
    private readonly GroupNode _schemaRoot;
}
