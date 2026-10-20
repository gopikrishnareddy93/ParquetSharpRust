using System;
using System.Text.Json;

namespace ParquetSharpRust;

public sealed class RowGroupReader : IDisposable
{
    internal RowGroupReader(
        JsonElement metadata,
        SchemaDescriptor schema,
        int rowGroupIndex,
        Func<int, int, JsonDocument> readColumn)
    {
        _metadata = metadata.Clone();
        _schema = schema;
        _rowGroupIndex = rowGroupIndex;
        _readColumn = readColumn;
    }

    public RowGroupMetaData MetaData => new RowGroupMetaData(_metadata, _schema);

    public ColumnReader Column(int i)
    {
        if ((uint)i >= (uint)_schema.NumColumns) throw new ArgumentOutOfRangeException(nameof(i));
        _schema.Column(i).EnsureSupportedNesting();
        using var data = _readColumn(_rowGroupIndex, i);
        return ColumnReader.Create(data.RootElement, _schema.Column(i), i);
    }

    public void Dispose() { }

    private readonly JsonElement _metadata;
    private readonly SchemaDescriptor _schema;
    private readonly int _rowGroupIndex;
    private readonly Func<int, int, JsonDocument> _readColumn;
}
