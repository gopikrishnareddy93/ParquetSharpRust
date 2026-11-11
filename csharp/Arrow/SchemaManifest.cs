using System;
using System.Collections.Generic;
using Apache.Arrow;
using Apache.Arrow.Types;

namespace ParquetSharpRust.Arrow;

public sealed class SchemaField
{
    internal SchemaField(Field field, int columnIndex, IReadOnlyList<SchemaField> children)
    {
        Field = field;
        ColumnIndex = columnIndex;
        Children = children;
    }

    public Field Field { get; }
    public int ColumnIndex { get; }
    public IReadOnlyList<SchemaField> Children { get; }
}

public sealed class SchemaManifest
{
    internal SchemaManifest(Apache.Arrow.Schema schema)
    {
        var columnIndex = 0;
        var fields = new SchemaField[schema.FieldsList.Count];
        for (var i = 0; i < fields.Length; ++i)
            fields[i] = BuildField(schema.FieldsList[i], null, ref columnIndex);
        SchemaFields = System.Array.AsReadOnly(fields);
    }

    private SchemaField BuildField(Field field, SchemaField? parent, ref int columnIndex)
    {
        SchemaField schemaField;
        if (field.DataType is NestedType nested)
        {
            var children = new SchemaField[nested.Fields.Count];
            schemaField = new SchemaField(field, -1, System.Array.AsReadOnly(children));
            for (var i = 0; i < children.Length; ++i)
                children[i] = BuildField(nested.Fields[i], schemaField, ref columnIndex);
        }
        else
        {
            schemaField = new SchemaField(field, columnIndex++, System.Array.Empty<SchemaField>());
            _columns.Add(schemaField);
        }
        _parents[schemaField] = parent;
        return schemaField;
    }

    public IReadOnlyList<SchemaField> SchemaFields { get; }

    public SchemaField SchemaField(int fieldIndex)
    {
        if ((uint)fieldIndex >= (uint)SchemaFields.Count) throw new ArgumentOutOfRangeException(nameof(fieldIndex));
        return SchemaFields[fieldIndex];
    }

    public SchemaField GetColumnField(int columnIndex)
    {
        if ((uint)columnIndex >= (uint)_columns.Count) throw new ArgumentOutOfRangeException(nameof(columnIndex));
        return _columns[columnIndex];
    }

    public SchemaField? GetParent(SchemaField field)
    {
        if (field == null) throw new ArgumentNullException(nameof(field));
        if (!_parents.TryGetValue(field, out var parent))
            throw new ArgumentException("The field does not belong to this manifest.", nameof(field));
        return parent;
    }

    private readonly List<SchemaField> _columns = new();
    private readonly Dictionary<SchemaField, SchemaField?> _parents = new();
}
