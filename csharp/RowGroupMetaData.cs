using System;
using System.Text.Json;

namespace ParquetSharpRust;

public sealed class RowGroupMetaData
{
    internal RowGroupMetaData(JsonElement metadata, SchemaDescriptor schema)
    {
        _metadata = metadata.Clone();
        _schema = schema;
    }

    public ColumnChunkMetaData GetColumnChunkMetaData(int i)
    {
        var columns = _metadata.GetProperty("columns");
        if ((uint)i >= (uint)columns.GetArrayLength()) throw new ArgumentOutOfRangeException(nameof(i));
        return new ColumnChunkMetaData(columns[i]);
    }

    public ColumnIndex? GetColumnIndex(int i) => GetColumnChunkMetaData(i).ColumnIndex;

    public OffsetIndex? GetOffsetIndex(int i) => GetColumnChunkMetaData(i).OffsetIndex;

    public WriterProperties.SortingColumn[] SortingColumns()
    {
        var columns = _metadata.GetProperty("sortingColumns");
        var result = new WriterProperties.SortingColumn[columns.GetArrayLength()];
        var index = 0;
        foreach (var column in columns.EnumerateArray())
        {
            result[index++] = new WriterProperties.SortingColumn(
                column.GetProperty("columnIndex").GetInt32(),
                column.GetProperty("descending").GetBoolean(),
                column.GetProperty("nullsFirst").GetBoolean());
        }
        return result;
    }

    public long? FileOffset => _metadata.TryGetProperty("fileOffset", out var value) && value.ValueKind != JsonValueKind.Null
        ? value.GetInt64()
        : null;
    public int NumColumns => _metadata.GetProperty("columns").GetArrayLength();
    public long NumRows => _metadata.GetProperty("numRows").GetInt64();
    public short? Ordinal => _metadata.TryGetProperty("ordinal", out var value) && value.ValueKind != JsonValueKind.Null
        ? value.GetInt16()
        : null;
    public SchemaDescriptor Schema => _schema;
    public long TotalByteSize => _metadata.GetProperty("totalByteSize").GetInt64();
    public long TotalCompressedSize => _metadata.GetProperty("totalCompressedSize").GetInt64();

    private readonly JsonElement _metadata;
    private readonly SchemaDescriptor _schema;
}
