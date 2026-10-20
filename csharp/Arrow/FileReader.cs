using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

    private FileReader((ParquetFileReader Reader, int BatchSize) input)
    {
        ParquetReader = input.Reader;
        _batchSize = input.BatchSize;
        try
        {
            using var metadata = ParquetReader.FileMetaData;
            var fields = Enumerable.Range(0, metadata.NumColumns).Select(i => ArrowColumn.FromDescriptor(metadata.Schema.Column(i))).ToArray();
            Schema = RestoreSchema(fields, metadata.KeyValueMetadata);
            _columns = Schema.FieldsList.Select(ArrowColumn.ForRead).ToArray();
            SchemaManifest = new SchemaManifest(Schema);
            _numRowGroups = metadata.NumRowGroups;
        }
        catch { ParquetReader.Dispose(); throw; }
    }

    public ParquetFileReader ParquetReader { get; }
    public ArrowSchema Schema { get; }
    public SchemaManifest SchemaManifest { get; }
    public int NumRowGroups { get { Check(); return _numRowGroups; } }

    public IArrowArrayStream GetRecordBatchReader(int[]? rowGroups = null, int[]? columns = null)
    {
        Check();
        var groups = rowGroups == null ? Enumerable.Range(0, NumRowGroups).ToArray() : (int[])rowGroups.Clone();
        var selected = columns == null ? Enumerable.Range(0, _columns.Length).ToArray() : (int[])columns.Clone();
        foreach (var group in groups)
            if ((uint)group >= (uint)NumRowGroups) throw new ArgumentOutOfRangeException(nameof(rowGroups));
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

    private static (ParquetFileReader, int) Open(Func<ParquetFileReader> open, ArrowReaderProperties? options)
    {
        var batchSize = checked((int)(options ?? ArrowReaderProperties.GetDefault()).BatchSize);
        return (open(), batchSize);
    }

    private static ArrowSchema RestoreSchema(Field[] fields, IReadOnlyDictionary<string, string> metadata)
    {
        if (!metadata.TryGetValue("ARROW:schema", out var encoded))
            return new ArrowSchema(fields, metadata);
        using var stream = new ArrowStreamReader(Convert.FromBase64String(encoded));
        var stored = stream.Schema;
        if (stored.FieldsList.Count != fields.Length) throw new ParquetException("Stored Arrow schema does not match the Parquet column count.");
        var restored = new Field[fields.Length];
        for (var index = 0; index < fields.Length; ++index)
        {
            var actual = stored.GetFieldByIndex(index);
            var expected = fields[index];
            var matchingType = ArrowColumn.SameType(actual.DataType, expected.DataType);
            if (actual.DataType is TimestampType timestamp && expected.DataType is TimestampType parquetTimestamp)
            {
                matchingType = string.IsNullOrEmpty(timestamp.Timezone) == string.IsNullOrEmpty(parquetTimestamp.Timezone);
                actual = new Field(actual.Name, new TimestampType(parquetTimestamp.Unit, timestamp.Timezone), actual.IsNullable, actual.Metadata);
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
            if (actual.Name != expected.Name || actual.IsNullable != expected.IsNullable || !matchingType)
                throw new ParquetException($"Stored Arrow field {index} does not match the Parquet schema.");
            restored[index] = actual;
        }
        return new ArrowSchema(restored, stored.Metadata);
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
            Schema = new ArrowSchema(columns.Select(i => owner.Schema.GetFieldByIndex(i)), owner.Schema.Metadata);
        }
        public ArrowSchema Schema { get; }
        public ValueTask<RecordBatch> ReadNextRecordBatchAsync(CancellationToken cancellationToken = default)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(BatchStream));
            if (_faulted) throw new InvalidOperationException("The Arrow batch stream is faulted.");
            _owner.Check();
            cancellationToken.ThrowIfCancellationRequested();
            var arrays = new List<IArrowArray>();
            try
            {
                while (_remaining == 0)
                {
                    ReleaseGroup();
                    if (_groupIndex == _groups.Length) return new ValueTask<RecordBatch>((RecordBatch)null!);
                    _group = _owner.ParquetReader.RowGroup(_groups[_groupIndex++]);
                    _remaining = _group.MetaData.NumRows;
                    foreach (var index in _selected) _readers.Add(_group.Column(index));
                }
                var count = (int)Math.Min(_remaining, _owner._batchSize);
                for (var index = 0; index < _selected.Length; ++index)
                    arrays.Add(_owner._columns[_selected[index]].Read(_readers[index], count));
                var batch = new RecordBatch(Schema, arrays, count);
                _remaining -= count;
                return new ValueTask<RecordBatch>(batch);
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
        private readonly List<ColumnReader> _readers = new List<ColumnReader>();
        private RowGroupReader? _group;
        private int _groupIndex;
        private long _remaining;
        private bool _disposed;
        private bool _faulted;
    }

    private readonly ArrowColumn[] _columns;
    private readonly int _batchSize;
    private readonly int _numRowGroups;
    private bool _disposed;
}
