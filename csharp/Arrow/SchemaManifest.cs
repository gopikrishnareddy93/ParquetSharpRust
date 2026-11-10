using System;
using System.Collections.Generic;
using System.Linq;
using Apache.Arrow;

namespace ParquetSharpRust.Arrow;

public sealed class SchemaField
{
    internal SchemaField(Field field, int columnIndex) { Field = field; ColumnIndex = columnIndex; }
    public Field Field { get; }
    public int ColumnIndex { get; }
    public IReadOnlyList<SchemaField> Children { get; } = System.Array.Empty<SchemaField>();
}

public sealed class SchemaManifest
{
    internal SchemaManifest(Apache.Arrow.Schema schema)
        => SchemaFields = System.Array.AsReadOnly(schema.FieldsList.Select((field, index) => new SchemaField(field, index)).ToArray());
    public IReadOnlyList<SchemaField> SchemaFields { get; }
    public SchemaField SchemaField(int fieldIndex)
    {
        if ((uint)fieldIndex >= (uint)SchemaFields.Count) throw new ArgumentOutOfRangeException(nameof(fieldIndex));
        return SchemaFields[fieldIndex];
    }
    public SchemaField GetColumnField(int columnIndex) => SchemaField(columnIndex);
    public SchemaField? GetParent(SchemaField field)
    {
        if (field == null) throw new ArgumentNullException(nameof(field));
        if (!SchemaFields.Contains(field)) throw new ArgumentException("The field does not belong to this manifest.", nameof(field));
        return null;
    }
}
