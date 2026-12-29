using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Apache.Arrow.Types;
using ArrowSchema = Apache.Arrow.Schema;

namespace ParquetSharpRust.Arrow;

public sealed class FileReader : IDisposable
{
    public FileReader(string path, ReaderProperties? properties = null, ArrowReaderProperties? arrowProperties = null)
        : this(Open(() => new ParquetFileReader(path, properties ?? ReaderProperties.GetDefaultReaderProperties()), arrowProperties)) { }
    public FileReader(Stream stream, ReaderProperties? properties = null, ArrowReaderProperties? arrowProperties = null, bool leaveOpen = false)
        : this(Open(() => new ParquetFileReader(stream, properties ?? ReaderProperties.GetDefaultReaderProperties(), leaveOpen), arrowProperties)) { }
    public FileReader(IO.RandomAccessFile file, ReaderProperties? properties = null, ArrowReaderProperties? arrowProperties = null)
        : this(Open(() => new ParquetFileReader(file, properties ?? ReaderProperties.GetDefaultReaderProperties()), arrowProperties)) { }

    private FileReader((ParquetFileReader Reader, ArrowReaderProperties Options) input)
    {
        ParquetReader = input.Reader;
        _options = input.Options;
        _batchSize = checked((int)_options.BatchSize);
        try
        {
            using var metadata = ParquetReader.FileMetaData;
            var fields = ArrowColumn.FromParquetSchema(metadata.Schema, _options);
            Schema = RestoreSchema(fields, metadata.KeyValueMetadata, _options);
            _columns = ArrowColumn.ForReadSchema(Schema, fields, metadata.Schema);
            _leafStarts = new int[_columns.Length];
            var leafOffset = 0;
            var canUseCdi = _columns.Length > 0;
            for (var i = 0; i < _columns.Length; ++i)
            {
                _leafStarts[i] = leafOffset;
                leafOffset += _columns[i].LeafCount;
                if (!_columns[i].SupportsReadCdi)
                    canUseCdi = false;
            }
            if (canUseCdi)
            {
                var cdiFields = new Field[_columns.Length];
                for (var i = 0; i < _columns.Length; ++i)
                    cdiFields[i] = _columns[i].CdiField;
                _cdiTargetSchema = new ArrowSchema(cdiFields, null);
            }
            SchemaManifest = new SchemaManifest(Schema);
            _numRowGroups = metadata.NumRowGroups;
            _rowGroupRowCounts = new long[_numRowGroups];
            for (var i = 0; i < _numRowGroups; ++i)
                _rowGroupRowCounts[i] = metadata.RowGroup(i).NumRows;
        }
        catch { ParquetReader.Dispose(); throw; }
    }

    public ParquetFileReader ParquetReader { get; }
    public ArrowSchema Schema { get; }
    public SchemaManifest SchemaManifest { get; }
    public int NumRowGroups { get { Check(); return _numRowGroups; } }

    public ReaderMetricsSnapshot GetMetricsSnapshot()
    {
        Check();
        return ParquetReader.GetMetricsSnapshot();
    }

    public IArrowArrayStream GetRecordBatchReader(int[]? rowGroups = null, int[]? columns = null)
    {
        Check();
        int[] groups;
        if (rowGroups == null)
        {
            groups = new int[_numRowGroups];
            for (var i = 0; i < groups.Length; ++i) groups[i] = i;
        }
        else
        {
            groups = (int[])rowGroups.Clone();
            foreach (var group in groups)
                if ((uint)group >= (uint)_numRowGroups) throw new ArgumentOutOfRangeException(nameof(rowGroups));
        }

        int[] selected;
        if (columns == null)
        {
            selected = new int[_columns.Length];
            for (var i = 0; i < selected.Length; ++i) selected[i] = i;
        }
        else
        {
            selected = (int[])columns.Clone();
            foreach (var column in selected)
                if ((uint)column >= (uint)_columns.Length) throw new ArgumentOutOfRangeException(nameof(columns));
        }
        return new BatchStream(this, groups, selected);
    }

    public IArrowArrayStream GetRecordBatchReader(ReadOnlySpan<int> rowGroups, ReadOnlySpan<int> columns)
    {
        Check();
        var groups = rowGroups.ToArray();
        foreach (var group in groups)
            if ((uint)group >= (uint)_numRowGroups) throw new ArgumentOutOfRangeException(nameof(rowGroups));

        var selected = columns.ToArray();
        foreach (var column in selected)
            if ((uint)column >= (uint)_columns.Length) throw new ArgumentOutOfRangeException(nameof(columns));

        return new BatchStream(this, groups, selected);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ParquetReader.Dispose();
    }

    private static (ParquetFileReader, ArrowReaderProperties) Open(Func<ParquetFileReader> open, ArrowReaderProperties? options)
    {
        var cloned = (options ?? ArrowReaderProperties.GetDefault()).Clone();
        return (open(), cloned);
    }

    private static ArrowSchema RestoreSchema(Field[] fields, IReadOnlyDictionary<string, string> metadata, ArrowReaderProperties options)
    {
        if (!metadata.TryGetValue("ARROW:schema", out var encoded))
            return new ArrowSchema(fields, metadata);
        using var stream = new ArrowStreamReader(Convert.FromBase64String(encoded));
        var stored = stream.Schema;
        if (stored.FieldsList.Count != fields.Length) throw new ParquetException("Stored Arrow schema does not match the Parquet column count.");
        var restored = new Field[fields.Length];
        for (var index = 0; index < fields.Length; ++index)
            restored[index] = RestoreField(stored.GetFieldByIndex(index), fields[index], options, allowRename: false, index);
        return new ArrowSchema(restored, stored.Metadata);
    }

    private static Field RestoreField(Field actual, Field expected, ArrowReaderProperties options, bool allowRename, int index)
    {
        if ((!allowRename && actual.Name != expected.Name) || actual.IsNullable != expected.IsNullable)
            throw new ParquetException($"Stored Arrow field {index} does not match the Parquet schema.");

        if (expected.DataType is DictionaryType expectedDict && actual.DataType is not DictionaryType)
        {
            var innerExpected = new Field(expected.Name, expectedDict.ValueType, expected.IsNullable, expected.Metadata);
            var restoredInner = RestoreField(actual, innerExpected, options, allowRename, index);
            return new Field(actual.Name, new DictionaryType(expectedDict.IndexType, restoredInner.DataType, expectedDict.Ordered),
                actual.IsNullable, actual.Metadata);
        }

        if (actual.DataType is DictionaryType actualDict)
        {
            var expValueType = expected.DataType is DictionaryType expDict ? expDict.ValueType : expected.DataType;
            var actualInner = new Field(actual.Name, actualDict.ValueType, actual.IsNullable, actual.Metadata);
            var expectedInner = new Field(expected.Name, expValueType, expected.IsNullable, expected.Metadata);
            var restoredInner = RestoreField(actualInner, expectedInner, options, allowRename, index);
            return new Field(actual.Name, new DictionaryType(actualDict.IndexType, restoredInner.DataType, actualDict.Ordered),
                actual.IsNullable, actual.Metadata);
        }

        if (actual.DataType is ListType actualList && expected.DataType is (ListType or LargeListType))
        {
            var expChild = expected.DataType is ListType l ? l.ValueField : ((LargeListType)expected.DataType).ValueField;
            var restoredChild = RestoreField(actualList.ValueField, expChild, options, allowRename: true, index);
            IArrowType listType = options.ListType == ArrowTypeId.LargeList
                ? new LargeListType(restoredChild)
                : new ListType(restoredChild);
            return new Field(actual.Name, listType, actual.IsNullable, actual.Metadata);
        }

        if (actual.DataType is LargeListType actualLargeList && expected.DataType is (ListType or LargeListType))
        {
            var expChild = expected.DataType is ListType l ? l.ValueField : ((LargeListType)expected.DataType).ValueField;
            var restoredChild = RestoreField(actualLargeList.ValueField, expChild, options, allowRename: true, index);
            return new Field(actual.Name, new LargeListType(restoredChild), actual.IsNullable, actual.Metadata);
        }

        if (actual.DataType is FixedSizeListType actualFixedList && expected.DataType is (ListType or LargeListType))
        {
            var expChild = expected.DataType is ListType l ? l.ValueField : ((LargeListType)expected.DataType).ValueField;
            var restoredChild = RestoreField(actualFixedList.ValueField, expChild, options, allowRename: true, index);
            return new Field(actual.Name, new FixedSizeListType(restoredChild, actualFixedList.ListSize), actual.IsNullable, actual.Metadata);
        }

        if (actual.DataType is StructType actualStruct && expected.DataType is StructType expectedStruct)
        {
            if (actualStruct.Fields.Count != expectedStruct.Fields.Count)
                throw new ParquetException($"Stored Arrow field {index} does not match the Parquet schema.");
            var children = new Field[actualStruct.Fields.Count];
            for (var i = 0; i < children.Length; ++i)
                children[i] = RestoreField(actualStruct.Fields[i], expectedStruct.Fields[i], options, allowRename: false, index);
            return new Field(actual.Name, new StructType(children), actual.IsNullable, actual.Metadata);
        }

        if (actual.DataType is MapType actualMap && expected.DataType is MapType expectedMap)
        {
            var restoredKey = RestoreField(actualMap.KeyField, expectedMap.KeyField, options, allowRename: true, index);
            var restoredVal = RestoreField(actualMap.ValueField, expectedMap.ValueField, options, allowRename: true, index);
            var kvActual = actualMap.Fields[0];
            var kvField = new Field(kvActual.Name, new StructType(new[] { restoredKey, restoredVal }),
                kvActual.IsNullable, kvActual.Metadata);
            return new Field(actual.Name, new MapType(kvField, actualMap.KeySorted), actual.IsNullable, actual.Metadata);
        }

        var matchingType = ArrowColumn.SameType(actual.DataType, expected.DataType);
        IArrowType resolvedType = actual.DataType;
        if (actual.DataType is TimestampType timestamp && expected.DataType is TimestampType parquetTimestamp)
        {
            matchingType = string.IsNullOrEmpty(timestamp.Timezone) == string.IsNullOrEmpty(parquetTimestamp.Timezone);
            resolvedType = new TimestampType(parquetTimestamp.Unit, timestamp.Timezone);
        }
        else if (actual.DataType is Decimal32Type or Decimal64Type or Decimal128Type or Decimal256Type &&
                 expected.DataType is Decimal128Type)
            matchingType = ArrowColumn.DecimalParameters(actual.DataType) == ArrowColumn.DecimalParameters(expected.DataType);
        else if (actual.DataType is Date64Type && expected.DataType is Date32Type)
            matchingType = true;
        else if (actual.DataType is Time32Type { Unit: Apache.Arrow.Types.TimeUnit.Second } &&
                 expected.DataType is Time32Type { Unit: Apache.Arrow.Types.TimeUnit.Millisecond })
            matchingType = true;
        else if (actual.DataType is DurationType && expected.DataType is Int64Type)
            matchingType = true;
        else if (actual.DataType is (StringType or LargeStringType or StringViewType) &&
                 expected.DataType is (StringType or LargeStringType or StringViewType))
        {
            matchingType = true;
            if (options.BinaryType != ArrowTypeId.Binary) resolvedType = expected.DataType;
        }
        else if (actual.DataType is (BinaryType or LargeBinaryType or BinaryViewType) &&
                 expected.DataType is (BinaryType or LargeBinaryType or BinaryViewType))
        {
            matchingType = true;
            if (options.BinaryType != ArrowTypeId.Binary) resolvedType = expected.DataType;
        }

        if (!matchingType)
            throw new ParquetException($"Stored Arrow field {index} does not match the Parquet schema.");
        return new Field(actual.Name, resolvedType, actual.IsNullable, actual.Metadata);
    }

    private void Check()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(FileReader));
    }

    private sealed class BatchStream : IArrowArrayStream
    {
        internal BatchStream(FileReader owner, int[] groups, int[] columns)
        {
            _owner = owner;
            _groups = groups;
            _selected = columns;
            var schemaFields = new Field[columns.Length];
            var strictlyAscending = columns.Length > 0;
            for (var i = 0; i < columns.Length; ++i)
            {
                schemaFields[i] = owner.Schema.GetFieldByIndex(columns[i]);
                if (i > 0 && columns[i] <= columns[i - 1])
                    strictlyAscending = false;
            }
            Schema = new ArrowSchema(schemaFields, owner.Schema.Metadata);

            if (owner._cdiTargetSchema != null && strictlyAscending)
            {
                var totalLeaves = 0;
                for (var i = 0; i < columns.Length; ++i)
                    totalLeaves += owner._columns[columns[i]].LeafCount;
                var leafIndices = new nuint[totalLeaves];
                var pos = 0;
                for (var i = 0; i < columns.Length; ++i)
                {
                    var fieldIdx = columns[i];
                    var start = owner._leafStarts[fieldIdx];
                    var leafCount = owner._columns[fieldIdx].LeafCount;
                    for (var k = 0; k < leafCount; ++k)
                        leafIndices[pos++] = (nuint)(start + k);
                }
                _cdiLeafIndices = leafIndices;
            }
        }
        public ArrowSchema Schema { get; }
        public ValueTask<RecordBatch> ReadNextRecordBatchAsync(CancellationToken cancellationToken = default)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(BatchStream));
            if (_faulted) throw new InvalidOperationException("The Arrow batch stream is faulted.");
            _owner.Check();
            cancellationToken.ThrowIfCancellationRequested();

            if (_cdiLeafIndices != null)
            {
                try
                {
                    while (_remaining == 0)
                    {
                        if (_groupIndex == _groups.Length) return new ValueTask<RecordBatch>((RecordBatch)null!);
                        _currentRowGroup = _groups[_groupIndex++];
                        _rowOffset = 0;
                        _remaining = _owner._rowGroupRowCounts[_currentRowGroup];
                    }
                    var count = (int)Math.Min(_remaining, _owner._batchSize);
                    var cdiBatch = _owner.ParquetReader.ReadArrowBatch(
                        _currentRowGroup,
                        _rowOffset,
                        count,
                        _cdiLeafIndices,
                        _owner._cdiTargetSchema!,
                        cancellationToken);
                    if (cdiBatch == null)
                    {
                        _remaining = 0;
                        return new ValueTask<RecordBatch>((RecordBatch)null!);
                    }
                    _rowOffset += cdiBatch.Length;
                    _remaining -= cdiBatch.Length;
                    var batchArrays = new IArrowArray[_selected.Length];
                    try
                    {
                        for (var i = 0; i < _selected.Length; ++i)
                        {
                            var colArray = cdiBatch.Column(i);
                            var col = _owner._columns[_selected[i]];
                            if (col.RequiresReadValidation)
                                col.ValidateRead(colArray);
                            batchArrays[i] = colArray;
                        }
                    }
                    catch
                    {
                        cdiBatch.Dispose();
                        throw;
                    }
                    return new ValueTask<RecordBatch>(new RecordBatch(Schema, batchArrays, cdiBatch.Length));
                }
                catch (OperationCanceledException exception) when (
                    exception.CancellationToken == cancellationToken && cancellationToken.IsCancellationRequested)
                {
                    // The native read returns no batch and leaves the current offset unchanged.
                    throw;
                }
                catch
                {
                    _faulted = true;
                    throw;
                }
            }

            var arrays = new List<IArrowArray>(_selected.Length);
            try
            {
                while (_remaining == 0)
                {
                    ReleaseGroup();
                    if (_groupIndex == _groups.Length) return new ValueTask<RecordBatch>((RecordBatch)null!);
                    _group = _owner.ParquetReader.RowGroup(_groups[_groupIndex]);
                    var groupRows = _group.MetaData.NumRows;
                    foreach (var fieldIdx in _selected)
                    {
                        var start = _owner._leafStarts[fieldIdx];
                        var leafCount = _owner._columns[fieldIdx].LeafCount;
                        for (var k = 0; k < leafCount; ++k)
                            _readers.Add(_group.Column(start + k, cancellationToken));
                    }
                    ++_groupIndex;
                    _remaining = groupRows;
                }
                var count = (int)Math.Min(_remaining, _owner._batchSize);
                var readerOffset = 0;
                var readerSpan = CollectionsMarshal.AsSpan(_readers);
                for (var index = 0; index < _selected.Length; ++index)
                {
                    var column = _owner._columns[_selected[index]];
                    var leafCount = column.LeafCount;
                    arrays.Add(column.Read(readerSpan.Slice(readerOffset, leafCount), count));
                    readerOffset += leafCount;
                }
                var batch = new RecordBatch(Schema, arrays, count);
                _remaining -= count;
                return new ValueTask<RecordBatch>(batch);
            }
            catch (OperationCanceledException exception) when (
                _remaining == 0 && exception.CancellationToken == cancellationToken && cancellationToken.IsCancellationRequested)
            {
                ReleaseGroup();
                throw;
            }
            catch
            {
                _faulted = true;
                foreach (var array in arrays) array.Dispose();
                ReleaseGroup();
                throw;
            }
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseGroup();
        }
        private void ReleaseGroup()
        {
            foreach (var reader in _readers) reader.Dispose();
            _readers.Clear();
            _group?.Dispose();
            _group = null;
        }
        private readonly FileReader _owner;
        private readonly int[] _groups;
        private readonly int[] _selected;
        private readonly nuint[]? _cdiLeafIndices;
        private readonly List<ColumnReader> _readers = new List<ColumnReader>();
        private RowGroupReader? _group;
        private int _groupIndex;
        private int _currentRowGroup;
        private int _rowOffset;
        private long _remaining;
        private bool _disposed;
        private bool _faulted;
    }

    private readonly ArrowColumn[] _columns;
    private readonly int[] _leafStarts;
    private readonly long[] _rowGroupRowCounts;
    private readonly ArrowSchema? _cdiTargetSchema;
    private readonly ArrowReaderProperties _options;
    private readonly int _batchSize;
    private readonly int _numRowGroups;
    private bool _disposed;
}
