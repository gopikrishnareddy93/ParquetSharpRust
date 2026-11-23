using System;
using System.Collections.Generic;
using System.Text.Json;

namespace ParquetSharpRust;

public sealed class FileMetaData : IDisposable, IEquatable<FileMetaData>
{
    internal FileMetaData(JsonElement root, long size)
    {
        _root = root.Clone();
        _size = size;
    }

    public string CreatedBy => _root.GetProperty("createdBy").GetString() ?? string.Empty;
    public IReadOnlyDictionary<string, string> KeyValueMetadata
    {
        get
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in _root.GetProperty("keyValueMetadata").EnumerateObject())
                values[property.Name] = property.Value.GetString() ?? string.Empty;
            return values;
        }
    }
    public int NumColumns => _root.GetProperty("numColumns").GetInt32();
    public int NumRowGroups => _root.GetProperty("numRowGroups").GetInt32();
    public long NumRows => _root.GetProperty("numRows").GetInt64();
    public int NumSchemaElements => _root.GetProperty("numSchemaElements").GetInt32();
    public RowGroupMetaData RowGroup(int i)
    {
        var groups = _root.GetProperty("rowGroups");
        if ((uint)i >= (uint)groups.GetArrayLength()) throw new ArgumentOutOfRangeException(nameof(i));
        return new RowGroupMetaData(groups[i], Schema);
    }
    public SchemaDescriptor Schema => new SchemaDescriptor(GetColumns(),
        _root.GetProperty("schemaName").GetString() ?? "schema", _root.GetProperty("schemaTree"));
    public int Size => checked((int)_size);
    public ParquetVersion Version => _root.GetProperty("version").GetInt32() <= 1
        ? ParquetVersion.PARQUET_1_0 : ParquetVersion.PARQUET_2_6;
    public ApplicationVersion WriterVersion => new ApplicationVersion(CreatedBy);

    public bool Equals(FileMetaData? other) => other != null &&
        string.Equals(_root.GetRawText(), other._root.GetRawText(), StringComparison.Ordinal);
    public ParquetFileInspectionReport Inspect(ParquetInspectionOptions? options = null) =>
        ParquetInspector.Inspect(this, options);
    public void Dispose() { }

    private JsonElement[] GetColumns()
    {
        var schema = _root.GetProperty("schema");
        var columns = new JsonElement[schema.GetArrayLength()];
        var index = 0;
        foreach (var column in schema.EnumerateArray()) columns[index++] = column;
        return columns;
    }

    private readonly JsonElement _root;
    private readonly long _size;
}
