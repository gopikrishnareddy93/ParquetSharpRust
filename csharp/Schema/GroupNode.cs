using System;
using System.Collections.Generic;

namespace ParquetSharpRust.Schema;

public sealed class GroupNode : Node
{
    public GroupNode(string name, Repetition repetition, IReadOnlyList<Node> fields, LogicalType? logicalType)
        : this(name, repetition, fields, logicalType, -1)
    {
    }

    public GroupNode(string name, Repetition repetition, IReadOnlyList<Node> fields, LogicalType? logicalType = null, int fieldId = -1)
        : base(name, repetition, logicalType ?? LogicalType.None(), fieldId)
    {
        if (fields == null) throw new ArgumentNullException(nameof(fields));
        _fields = new Node[fields.Count];
        _fieldIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < fields.Count; ++index)
        {
            var field = fields[index] ?? throw new ArgumentException("Group fields cannot contain null.", nameof(fields));
            if (!_fieldIndex.TryAdd(field.Name, index))
                throw new ArgumentException($"Duplicate field name '{field.Name}'.", nameof(fields));
            if (field.Parent != null)
                throw new ArgumentException($"Node '{field.Name}' already belongs to a parent.", nameof(fields));
            _fields[index] = field;
        }
        foreach (var field in _fields) field.SetParent(this);
    }

    public GroupNode(string name, Repetition repetition, ReadOnlySpan<Node> fields, LogicalType? logicalType = null, int fieldId = -1)
        : base(name, repetition, logicalType ?? LogicalType.None(), fieldId)
    {
        _fields = new Node[fields.Length];
        _fieldIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < fields.Length; ++index)
        {
            var field = fields[index] ?? throw new ArgumentException("Group fields cannot contain null.", nameof(fields));
            if (!_fieldIndex.TryAdd(field.Name, index))
                throw new ArgumentException($"Duplicate field name '{field.Name}'.", nameof(fields));
            if (field.Parent != null)
                throw new ArgumentException($"Node '{field.Name}' already belongs to a parent.", nameof(fields));
            _fields[index] = field;
        }
        foreach (var field in _fields) field.SetParent(this);
    }

    public int FieldCount => _fields.Length;
    public Node[] Fields => (Node[])_fields.Clone();

    public int FieldIndex(Node node)
    {
        if (node == null) throw new ArgumentNullException(nameof(node));
        for (var index = 0; index < _fields.Length; ++index)
            if (ReferenceEquals(_fields[index], node)) return index;
        return -1;
    }

    public int FieldIndex(string name)
    {
        if (name == null) throw new ArgumentNullException(nameof(name));
        return _fieldIndex.TryGetValue(name, out var index) ? index : -1;
    }

    public Node Field(int i)
    {
        if ((uint)i >= (uint)_fields.Length) throw new ArgumentOutOfRangeException(nameof(i));
        return _fields[i];
    }

    public override Node DeepClone()
    {
        var fields = new Node[_fields.Length];
        for (var index = 0; index < fields.Length; ++index) fields[index] = _fields[index].DeepClone();
        return new GroupNode(Name, Repetition, fields, CloneLogicalType(LogicalType), FieldId);
    }

    public override bool Equals(Node? other)
    {
        if (other is not GroupNode group || !BaseEquals(group) || _fields.Length != group._fields.Length) return false;
        for (var index = 0; index < _fields.Length; ++index)
            if (!_fields[index].Equals(group._fields[index])) return false;
        return true;
    }

    public override string ToString() => $"{Repetition.ToString().ToLowerInvariant()} group {Name}";

    private readonly Node[] _fields;
    private readonly Dictionary<string, int> _fieldIndex;
}
