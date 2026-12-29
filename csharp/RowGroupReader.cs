using System;
using System.Text.Json;
using System.Threading;
using ParquetSharpRust.Schema;

namespace ParquetSharpRust;

public sealed class RowGroupReader : IDisposable
{
    internal RowGroupReader(
        JsonElement metadata,
        SchemaDescriptor schema,
        int rowGroupIndex,
        Func<int, int, ColumnDescriptor, LogicalTypeFactory, LogicalReadConverterFactory, Func<ColumnChunkMetaData>, CancellationToken, ColumnReader> readColumn,
        Func<int, int, VariantValue?[]> readVariant,
        Func<int, int, byte[]>? readBloomFilter = null,
        LogicalTypeFactory? logicalTypeFactory = null,
        LogicalReadConverterFactory? logicalReadConverterFactory = null,
        ParquetFileReader? fileReader = null)
    {
        _metadata = metadata.Clone();
        _schema = schema;
        _rowGroupIndex = rowGroupIndex;
        _readColumn = readColumn;
        _readVariant = readVariant;
        _readBloomFilter = readBloomFilter;
        _logicalTypeFactory = logicalTypeFactory ?? LogicalTypeFactory.Default;
        _logicalReadConverterFactory = logicalReadConverterFactory ?? LogicalReadConverterFactory.Default;
        _fileReader = fileReader;
    }

    public RowGroupMetaData MetaData => new RowGroupMetaData(_metadata, _schema);

    public BloomFilter? GetBloomFilter(int columnIndex)
    {
        if ((uint)columnIndex >= (uint)_schema.NumColumns) throw new ArgumentOutOfRangeException(nameof(columnIndex));
        if (_readBloomFilter == null) return null;
        var bitset = _readBloomFilter(_rowGroupIndex, columnIndex);
        if (bitset.Length == 0) return null;
        return new BloomFilter(bitset, _schema.Column(columnIndex).TypeLength);
    }

    public ColumnIndex? GetColumnIndex(int i) => MetaData.GetColumnIndex(i);

    public OffsetIndex? GetOffsetIndex(int i) => MetaData.GetOffsetIndex(i);

    public ColumnReader Column(int i) => Column(i, CancellationToken.None);

    public ColumnReader Column(int i, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if ((uint)i >= (uint)_schema.NumColumns) throw new ArgumentOutOfRangeException(nameof(i));
        var descriptor = _schema.Column(i);
        descriptor.EnsureSupportedNesting();
        return _readColumn(
            _rowGroupIndex,
            i,
            descriptor,
            _logicalTypeFactory,
            _logicalReadConverterFactory,
            () => MetaData.GetColumnChunkMetaData(i),
            cancellationToken);
    }

    public VariantValue?[] ReadVariant(string name)
    {
        if (name == null) throw new ArgumentNullException(nameof(name));
        var group = FindVariantGroupByName(_schema.GroupNode, name)
            ?? throw new ArgumentException($"Schema does not contain a Variant group '{name}'.", nameof(name));
        return ReadVariant(group);
    }

    public VariantValue?[] ReadVariant(int fieldIndex)
    {
        var root = _schema.GroupNode;
        if ((uint)fieldIndex < (uint)root.FieldCount
            && root.Field(fieldIndex) is GroupNode topGroup
            && topGroup.LogicalType is VariantLogicalType)
        {
            return ReadVariant(topGroup);
        }
        if ((uint)fieldIndex < (uint)_schema.NumColumns)
        {
            for (Node? node = _schema.Column(fieldIndex).SchemaNode; node != null; node = node.Parent)
            {
                if (node is GroupNode group && group.LogicalType is VariantLogicalType)
                {
                    var firstCol = FindFirstLeafColumnIndex(group);
                    if (firstCol == fieldIndex)
                        return _readVariant(_rowGroupIndex, firstCol);
                    break;
                }
            }
        }
        if ((uint)fieldIndex >= (uint)root.FieldCount && (uint)fieldIndex >= (uint)_schema.NumColumns)
            throw new ArgumentOutOfRangeException(nameof(fieldIndex));
        throw new ArgumentException($"Field or column index {fieldIndex} is not a Variant group.", nameof(fieldIndex));
    }

    public VariantValue?[] ReadVariant(GroupNode variantNode)
    {
        if (variantNode == null) throw new ArgumentNullException(nameof(variantNode));
        if (variantNode.LogicalType is not VariantLogicalType)
            throw new ArgumentException($"Group '{variantNode.Name}' does not have VariantLogicalType.", nameof(variantNode));
        ColumnDescriptor.ValidateVariantGroup(variantNode);
        var firstCol = FindFirstLeafColumnIndex(variantNode);
        if (firstCol < 0)
            throw new ArgumentException($"Variant group '{variantNode.Name}' does not belong to this file schema.", nameof(variantNode));
        return _readVariant(_rowGroupIndex, firstCol);
    }

    private static GroupNode? FindVariantGroupByName(GroupNode current, string name)
    {
        for (var i = 0; i < current.FieldCount; ++i)
        {
            if (current.Field(i) is not GroupNode child) continue;
            if (child.LogicalType is VariantLogicalType)
            {
                if (string.Equals(child.Path.ToDotString(), name, StringComparison.Ordinal)
                    || (ReferenceEquals(current.Parent, null) && string.Equals(child.Name, name, StringComparison.Ordinal)))
                {
                    return child;
                }
            }
            else
            {
                var nested = FindVariantGroupByName(child, name);
                if (nested != null) return nested;
            }
        }
        return null;
    }

    private int FindFirstLeafColumnIndex(GroupNode group)
    {
        for (var i = 0; i < _schema.NumColumns; ++i)
        {
            for (Node? node = _schema.Column(i).SchemaNode; node != null; node = node.Parent)
            {
                if (ReferenceEquals(node, group))
                    return i;
            }
        }
        var targetPath = group.Path.ToDotString();
        for (var i = 0; i < _schema.NumColumns; ++i)
        {
            for (Node? node = _schema.Column(i).SchemaNode; node != null; node = node.Parent)
            {
                if (node is GroupNode candidate
                    && string.Equals(candidate.Path.ToDotString(), targetPath, StringComparison.Ordinal)
                    && candidate.Equals(group))
                {
                    return i;
                }
            }
        }
        return -1;
    }

    public void Dispose() { }

    private readonly JsonElement _metadata;
    private readonly SchemaDescriptor _schema;
    private readonly int _rowGroupIndex;
    private readonly Func<int, int, ColumnDescriptor, LogicalTypeFactory, LogicalReadConverterFactory, Func<ColumnChunkMetaData>, CancellationToken, ColumnReader> _readColumn;
    private readonly Func<int, int, VariantValue?[]> _readVariant;
    private readonly Func<int, int, byte[]>? _readBloomFilter;
    private readonly LogicalTypeFactory _logicalTypeFactory;
    private readonly LogicalReadConverterFactory _logicalReadConverterFactory;
    private readonly ParquetFileReader? _fileReader;
}
