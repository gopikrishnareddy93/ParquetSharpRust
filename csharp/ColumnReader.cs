using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ParquetSharpRust;

public abstract class ColumnReader : IDisposable
{
    internal static ColumnReader CreateFromBinary(
        ReadOnlySpan<byte> data,
        ColumnDescriptor descriptor,
        int columnIndex,
        LogicalTypeFactory? logicalTypeFactory = null,
        LogicalReadConverterFactory? logicalReadConverterFactory = null,
        ParquetFileReader? fileReader = null,
        int rowGroupIndex = 0,
        Func<ColumnChunkMetaData>? columnChunkMetaDataFactory = null)
    {
        descriptor.EnsureSupportedNesting();
        if (data.Length < 32)
            throw new ParquetException("Native binary column buffer is truncated.");

        var flags = data[1];
        var hasDefLevels = (flags & 1) != 0;
        var hasRepLevels = (flags & 2) != 0;
        var fixedLen = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4, 4)));
        var recordCount = checked((int)BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(8, 8)));
        var valueCount = checked((int)BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(16, 8)));
        var bytePayloadLen = checked((int)BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(24, 8)));

        var offset = 32;
        short[]? definitions = null;
        if (hasDefLevels)
        {
            var defByteLen = checked(recordCount * sizeof(short));
            definitions = new short[recordCount];
            data.Slice(offset, defByteLen).CopyTo(MemoryMarshal.AsBytes(definitions.AsSpan()));
            offset += defByteLen;
        }

        var repetitions = Array.Empty<short>();
        if (hasRepLevels)
        {
            var repByteLen = checked(recordCount * sizeof(short));
            repetitions = new short[recordCount];
            data.Slice(offset, repByteLen).CopyTo(MemoryMarshal.AsBytes(repetitions.AsSpan()));
            offset += repByteLen;
        }

        var valuesSlice = data.Slice(offset);
        ColumnReader reader = descriptor.PhysicalType switch
        {
            PhysicalType.Boolean => new ColumnReader<bool>(
                descriptor,
                columnIndex,
                typeof(bool),
                ReadStructArray<bool>(valuesSlice, valueCount),
                definitions,
                recordCount,
                logicalTypeFactory,
                logicalReadConverterFactory),
            PhysicalType.Int32 => new ColumnReader<int>(
                descriptor,
                columnIndex,
                typeof(int),
                ReadStructArray<int>(valuesSlice, valueCount),
                definitions,
                recordCount,
                logicalTypeFactory,
                logicalReadConverterFactory),
            PhysicalType.Int64 => new ColumnReader<long>(
                descriptor,
                columnIndex,
                typeof(long),
                ReadStructArray<long>(valuesSlice, valueCount),
                definitions,
                recordCount,
                logicalTypeFactory,
                logicalReadConverterFactory),
            PhysicalType.Int96 => new ColumnReader<Int96>(
                descriptor,
                columnIndex,
                typeof(Int96),
                ReadStructArray<Int96>(valuesSlice, valueCount),
                definitions,
                recordCount,
                logicalTypeFactory,
                logicalReadConverterFactory),
            PhysicalType.Float => new ColumnReader<float>(
                descriptor,
                columnIndex,
                typeof(float),
                ReadStructArray<float>(valuesSlice, valueCount),
                definitions,
                recordCount,
                logicalTypeFactory,
                logicalReadConverterFactory),
            PhysicalType.Double => new ColumnReader<double>(
                descriptor,
                columnIndex,
                typeof(double),
                ReadStructArray<double>(valuesSlice, valueCount),
                definitions,
                recordCount,
                logicalTypeFactory,
                logicalReadConverterFactory),
            PhysicalType.ByteArray => CreateByteArrayReader(
                descriptor,
                columnIndex,
                valuesSlice,
                valueCount,
                bytePayloadLen,
                definitions,
                recordCount,
                logicalTypeFactory,
                logicalReadConverterFactory),
            PhysicalType.FixedLenByteArray => CreateFixedLenByteArrayReader(
                descriptor,
                columnIndex,
                valuesSlice,
                valueCount,
                fixedLen,
                bytePayloadLen,
                definitions,
                recordCount,
                logicalTypeFactory,
                logicalReadConverterFactory),
            _ => throw new NotSupportedException($"Unsupported physical reader type {descriptor.PhysicalType}.")
        };

        reader._repetitionLevels = repetitions;
        reader._fileReader = fileReader;
        reader._rowGroupIndex = rowGroupIndex;
        reader._columnChunkMetaDataFactory = columnChunkMetaDataFactory;
        return reader;
    }

    private static T[] ReadStructArray<T>(ReadOnlySpan<byte> source, int count)
        where T : unmanaged
    {
        if (count == 0) return Array.Empty<T>();
        var result = new T[count];
        var byteLen = checked(count * Unsafe.SizeOf<T>());
        source.Slice(0, byteLen).CopyTo(MemoryMarshal.AsBytes(result.AsSpan()));
        return result;
    }

    private static ColumnReader<byte[]> CreateByteArrayReader(
        ColumnDescriptor descriptor,
        int columnIndex,
        ReadOnlySpan<byte> valuesSlice,
        int valueCount,
        int bytePayloadLen,
        short[]? definitions,
        int recordCount,
        LogicalTypeFactory? logicalTypeFactory,
        LogicalReadConverterFactory? logicalReadConverterFactory)
    {
        var offsetsCount = checked(valueCount + 1);
        var offsetsByteLen = checked(offsetsCount * sizeof(int));
        var offsets = new int[offsetsCount];
        valuesSlice.Slice(0, offsetsByteLen).CopyTo(MemoryMarshal.AsBytes(offsets.AsSpan()));
        var payload = bytePayloadLen == 0
            ? Array.Empty<byte>()
            : valuesSlice.Slice(offsetsByteLen, bytePayloadLen).ToArray();
        return new ColumnReader<byte[]>(
            descriptor,
            columnIndex,
            typeof(byte[]),
            payload,
            offsets,
            fixedLength: -1,
            valueCount,
            definitions,
            recordCount,
            logicalTypeFactory,
            logicalReadConverterFactory);
    }

    private static ColumnReader<byte[]> CreateFixedLenByteArrayReader(
        ColumnDescriptor descriptor,
        int columnIndex,
        ReadOnlySpan<byte> valuesSlice,
        int valueCount,
        int fixedLen,
        int bytePayloadLen,
        short[]? definitions,
        int recordCount,
        LogicalTypeFactory? logicalTypeFactory,
        LogicalReadConverterFactory? logicalReadConverterFactory)
    {
        var payload = bytePayloadLen == 0
            ? Array.Empty<byte>()
            : valuesSlice.Slice(0, bytePayloadLen).ToArray();
        return new ColumnReader<byte[]>(
            descriptor,
            columnIndex,
            typeof(byte[]),
            payload,
            offsets: null,
            fixedLength: fixedLen,
            valueCount,
            definitions,
            recordCount,
            logicalTypeFactory,
            logicalReadConverterFactory);
    }

    protected ColumnReader(
        ColumnDescriptor descriptor,
        int columnIndex,
        Type elementType,
        object[] values,
        short[] definitionLevels,
        LogicalTypeFactory? logicalTypeFactory = null,
        LogicalReadConverterFactory? logicalReadConverterFactory = null)
        : this(
            descriptor,
            columnIndex,
            elementType,
            definitionLevels,
            definitionLevels?.Length ?? 0,
            logicalTypeFactory,
            logicalReadConverterFactory)
    {
    }

    internal ColumnReader(
        ColumnDescriptor descriptor,
        int columnIndex,
        Type elementType,
        short[]? definitionLevels,
        int recordCount,
        LogicalTypeFactory? logicalTypeFactory = null,
        LogicalReadConverterFactory? logicalReadConverterFactory = null)
    {
        ColumnDescriptor = descriptor;
        ColumnIndex = columnIndex;
        ElementType = elementType;
        _definitionLevels = definitionLevels;
        _recordCount = recordCount;
        LogicalTypeFactory = logicalTypeFactory ?? ParquetSharpRust.LogicalTypeFactory.Default;
        LogicalReadConverterFactory = logicalReadConverterFactory ?? ParquetSharpRust.LogicalReadConverterFactory.Default;
    }

    public ColumnDescriptor ColumnDescriptor { get; }
    public int ColumnIndex { get; }
    public Type ElementType { get; }
    public bool HasNext { get { ThrowIfDisposed(); return _recordIndex < _recordCount; } }
    public PhysicalType Type => ColumnDescriptor.PhysicalType;
    public LogicalReadConverterFactory LogicalReadConverterFactory { get; }
    public LogicalTypeFactory LogicalTypeFactory { get; }

    public abstract TReturn Apply<TReturn>(IColumnReaderVisitor<TReturn> visitor);

    public long Skip(long numRowsToSkip)
    {
        ThrowIfDisposed();
        if (numRowsToSkip < 0) throw new ArgumentOutOfRangeException(nameof(numRowsToSkip));
        if (numRowsToSkip == 0 || !HasNext) return 0;

        if (_repetitionLevels.Length == 0)
        {
            var remaining = _recordCount - _recordIndex;
            var toSkip = (int)Math.Min(numRowsToSkip, remaining);
            if (_definitionLevels == null)
            {
                _recordIndex += toSkip;
                _valueIndex += toSkip;
            }
            else
            {
                var maxDef = ColumnDescriptor.MaxDefinitionLevel;
                var defSpan = _definitionLevels.AsSpan(_recordIndex, toSkip);
                var definedCount = 0;
                for (var i = 0; i < defSpan.Length; ++i)
                {
                    if (defSpan[i] == maxDef) ++definedCount;
                }
                _recordIndex += toSkip;
                _valueIndex += definedCount;
            }
            _rowsRead += toSkip;
            _fileReader?.OnColumnRowsRead(_rowGroupIndex, _rowsRead);
            return toSkip;
        }

        long rows = 0;
        while (rows < numRowsToSkip && HasNext)
        {
            do
            {
                var defLevel = _definitionLevels != null ? _definitionLevels[_recordIndex] : ColumnDescriptor.MaxDefinitionLevel;
                ++_recordIndex;
                if (IsDefined(defLevel)) ++_valueIndex;
            } while (HasNext && PeekRepetitionLevel != 0);
            ++rows;
            ++_rowsRead;
        }
        if (rows > 0)
        {
            _fileReader?.OnColumnRowsRead(_rowGroupIndex, _rowsRead);
        }
        return rows;
    }

    public LogicalColumnReader LogicalReader(int bufferLength = 4096) =>
        LogicalReader(useNesting: false, bufferLength);

    public LogicalColumnReader LogicalReader(bool useNesting, int bufferLength = 4096)
    {
        ColumnDescriptor.EnsureSupportedNesting();
        var elementType = ColumnDescriptor.GetSystemTypes(
            LogicalTypeFactory ?? ParquetSharpRust.LogicalTypeFactory.Default, null, useNesting).Item3;
        return LogicalColumnReader.Create(this, elementType, bufferLength);
    }

    public LogicalColumnReader<TElement> LogicalReader<TElement>(int bufferLength = 4096) =>
        new LogicalColumnReader<TElement>(this, bufferLength);

    public LogicalColumnReader<TElement> LogicalReaderOverride<TElement>(int bufferLength = 4096) =>
        new LogicalColumnReader<TElement>(this, bufferLength);

    public virtual void Dispose() => _disposed = true;

    internal bool IsDefined(short level) => ColumnDescriptor.MaxDefinitionLevel == 0 ||
        level == ColumnDescriptor.MaxDefinitionLevel;

    internal short PeekDefinitionLevel => _definitionLevels != null ? _definitionLevels[_recordIndex] : ColumnDescriptor.MaxDefinitionLevel;
    internal short PeekRepetitionLevel => _repetitionLevels.Length != 0 ? _repetitionLevels[_recordIndex] : (short)0;

    internal ColumnChunkMetaData? GetColumnChunkMetaData() => _columnChunkMetaDataFactory?.Invoke();

    internal object? ReadNextValue(out short definitionLevel)
    {
        ThrowIfDisposed();
        if (_recordIndex == _recordCount) throw new InvalidOperationException("The column reader has no more values.");
        var recordIndex = _recordIndex++;
        if (_repetitionLevels.Length == 0 || _repetitionLevels[recordIndex] == 0)
        {
            ++_rowsRead;
            _fileReader?.OnColumnRowsRead(_rowGroupIndex, _rowsRead);
        }
        definitionLevel = _definitionLevels != null ? _definitionLevels[recordIndex] : ColumnDescriptor.MaxDefinitionLevel;
        if (!IsDefined(definitionLevel)) return null;
        return GetBoxedValueAt(_valueIndex++);
    }

    private protected abstract object GetBoxedValueAt(int valueIndex);

    internal int AdvanceFlatBatch(
        int maxRecords,
        out ReadOnlySpan<short> defLevels,
        out int valueStartIndex,
        out int valuesRead)
    {
        ThrowIfDisposed();
        var available = _recordCount - _recordIndex;
        var count = Math.Min(maxRecords, available);
        valueStartIndex = _valueIndex;
        if (count <= 0)
        {
            defLevels = default;
            valuesRead = 0;
            return 0;
        }

        if (_definitionLevels == null)
        {
            defLevels = default;
            valuesRead = count;
        }
        else
        {
            defLevels = _definitionLevels.AsSpan(_recordIndex, count);
            var maxDef = ColumnDescriptor.MaxDefinitionLevel;
            var defined = 0;
            for (var i = 0; i < defLevels.Length; ++i)
            {
                if (defLevels[i] == maxDef) ++defined;
            }
            valuesRead = defined;
        }

        _recordIndex += count;
        _valueIndex += valuesRead;
        _rowsRead += count;
        _fileReader?.OnColumnRowsRead(_rowGroupIndex, _rowsRead);
        return count;
    }

    internal void RecordBatchAdvanced(int recordsRead, int nonNullValuesRead, int topLevelRowsRead)
    {
        _recordIndex += recordsRead;
        _valueIndex += nonNullValuesRead;
        if (topLevelRowsRead > 0)
        {
            _rowsRead += topLevelRowsRead;
            _fileReader?.OnColumnRowsRead(_rowGroupIndex, _rowsRead);
        }
    }

    internal short[]? RawDefinitionLevels => _definitionLevels;
    internal short[] RawRepetitionLevels => _repetitionLevels;
    internal int CurrentRecordIndex => _recordIndex;
    internal int CurrentValueIndex => _valueIndex;
    internal int TotalRecordCount => _recordCount;

    internal void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnReader));
    }

    private readonly short[]? _definitionLevels;
    private readonly int _recordCount;
    private short[] _repetitionLevels = Array.Empty<short>();
    private ParquetFileReader? _fileReader;
    private Func<ColumnChunkMetaData>? _columnChunkMetaDataFactory;
    private int _rowGroupIndex;
    private long _rowsRead;
    private int _recordIndex;
    private int _valueIndex;
    private bool _disposed;
}

public sealed class ColumnReader<TValue> : ColumnReader
{
    internal ColumnReader(
        ColumnDescriptor descriptor,
        int columnIndex,
        Type elementType,
        TValue[] values,
        short[]? definitionLevels,
        int recordCount,
        LogicalTypeFactory? logicalTypeFactory = null,
        LogicalReadConverterFactory? logicalReadConverterFactory = null)
        : base(descriptor, columnIndex, elementType, definitionLevels, recordCount, logicalTypeFactory, logicalReadConverterFactory)
    {
        _values = values;
        _valueCount = values.Length;
    }

    internal ColumnReader(
        ColumnDescriptor descriptor,
        int columnIndex,
        Type elementType,
        byte[] bytePayload,
        int[]? offsets,
        int fixedLength,
        int valueCount,
        short[]? definitionLevels,
        int recordCount,
        LogicalTypeFactory? logicalTypeFactory = null,
        LogicalReadConverterFactory? logicalReadConverterFactory = null)
        : base(descriptor, columnIndex, elementType, definitionLevels, recordCount, logicalTypeFactory, logicalReadConverterFactory)
    {
        _bytePayload = bytePayload;
        _byteOffsets = offsets;
        _fixedLength = fixedLength;
        _valueCount = valueCount;
    }

    public new Type ElementType => base.ElementType;

    public new long Skip(long numRowsToSkip) => base.Skip(numRowsToSkip);

    internal TValue[] MaterializedValues => _values ??= MaterializeByteSlices();
    internal byte[]? RawBytePayload => _bytePayload;
    internal int[]? RawByteOffsets => _byteOffsets;
    internal int RawFixedLength => _fixedLength;

    internal byte[] GetByteSliceAt(int valueIndex)
    {
        if (_values != null)
            return Unsafe.As<TValue, byte[]>(ref _values[valueIndex]);
        var payload = _bytePayload!;
        if (_byteOffsets != null)
        {
            var start = _byteOffsets[valueIndex];
            var len = _byteOffsets[valueIndex + 1] - start;
            if (len == 0) return Array.Empty<byte>();
            var slice = new byte[len];
            Buffer.BlockCopy(payload, start, slice, 0, len);
            return slice;
        }
        else
        {
            var len = _fixedLength;
            if (len <= 0) return Array.Empty<byte>();
            var start = valueIndex * len;
            var slice = new byte[len];
            Buffer.BlockCopy(payload, start, slice, 0, len);
            return slice;
        }
    }

    private TValue[] MaterializeByteSlices()
    {
        if (typeof(TValue) != typeof(byte[]))
            return Array.Empty<TValue>();
        var count = _valueCount;
        if (count == 0)
            return Array.Empty<TValue>();
        var result = new byte[count][];
        var payload = _bytePayload!;
        if (_byteOffsets != null)
        {
            var offsets = _byteOffsets;
            for (var i = 0; i < count; ++i)
            {
                var start = offsets[i];
                var len = offsets[i + 1] - start;
                if (len == 0)
                {
                    result[i] = Array.Empty<byte>();
                }
                else
                {
                    var slice = new byte[len];
                    Buffer.BlockCopy(payload, start, slice, 0, len);
                    result[i] = slice;
                }
            }
        }
        else
        {
            var len = _fixedLength;
            for (var i = 0; i < count; ++i)
            {
                if (len <= 0)
                {
                    result[i] = Array.Empty<byte>();
                }
                else
                {
                    var slice = new byte[len];
                    Buffer.BlockCopy(payload, i * len, slice, 0, len);
                    result[i] = slice;
                }
            }
        }
        return (TValue[])(object)result;
    }

    private protected override object GetBoxedValueAt(int valueIndex)
    {
        if (typeof(TValue) == typeof(byte[]) && _values == null)
            return GetByteSliceAt(valueIndex);
        return MaterializedValues[valueIndex]!;
    }

    public override TReturn Apply<TReturn>(IColumnReaderVisitor<TReturn> visitor)
    {
        ThrowIfDisposed();
        if (visitor == null) throw new ArgumentNullException(nameof(visitor));
        return visitor.OnColumnReader(this);
    }

    public long ReadBatch(long batchSize, Span<TValue> values, out long valuesRead)
    {
        return ReadBatch(batchSize, default, default, values, out valuesRead);
    }

    public long ReadBatch(
        long batchSize,
        Span<short> defLevels,
        Span<short> repLevels,
        Span<TValue> values,
        out long valuesRead)
    {
        ThrowIfDisposed();
        if (batchSize < 0 || batchSize > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(batchSize));
        var requested = (int)batchSize;
        if (values.Length < requested) throw new ArgumentException("The destination values span is smaller than batchSize.", nameof(values));
        if (!defLevels.IsEmpty && defLevels.Length < requested)
            throw new ArgumentException("The definition-level span is smaller than batchSize.", nameof(defLevels));
        if (!repLevels.IsEmpty && repLevels.Length < requested)
            throw new ArgumentException("The repetition-level span is smaller than batchSize.", nameof(repLevels));

        var availableRecords = TotalRecordCount - CurrentRecordIndex;
        var recordsToRead = Math.Min(requested, availableRecords);
        if (recordsToRead <= 0)
        {
            valuesRead = 0;
            return 0;
        }

        var rawDefs = RawDefinitionLevels;
        var rawReps = RawRepetitionLevels;
        var recordStart = CurrentRecordIndex;
        var valueStart = CurrentValueIndex;
        var maxDef = ColumnDescriptor.MaxDefinitionLevel;

        if (!defLevels.IsEmpty)
        {
            if (rawDefs != null)
                rawDefs.AsSpan(recordStart, recordsToRead).CopyTo(defLevels);
            else
                defLevels.Slice(0, recordsToRead).Fill(maxDef);
        }

        if (!repLevels.IsEmpty)
        {
            if (rawReps.Length != 0)
                rawReps.AsSpan(recordStart, recordsToRead).CopyTo(repLevels);
            else
                repLevels.Slice(0, recordsToRead).Clear();
        }

        var nonNullCount = 0;
        if (rawDefs == null || maxDef == 0)
        {
            nonNullCount = recordsToRead;
        }
        else
        {
            var defSlice = rawDefs.AsSpan(recordStart, recordsToRead);
            for (var i = 0; i < defSlice.Length; ++i)
            {
                if (defSlice[i] == maxDef) ++nonNullCount;
            }
        }

        var topLevelRows = 0;
        if (rawReps.Length == 0)
        {
            topLevelRows = recordsToRead;
        }
        else
        {
            var repSlice = rawReps.AsSpan(recordStart, recordsToRead);
            for (var i = 0; i < repSlice.Length; ++i)
            {
                if (repSlice[i] == 0) ++topLevelRows;
            }
        }

        if (nonNullCount > 0)
        {
            if (typeof(TValue) == typeof(byte[]) && _values == null)
            {
                var destBytes = MemoryMarshal.CreateSpan(
                    ref Unsafe.As<TValue, byte[]>(ref MemoryMarshal.GetReference(values)),
                    nonNullCount);
                for (var i = 0; i < nonNullCount; ++i)
                {
                    destBytes[i] = GetByteSliceAt(valueStart + i);
                }
            }
            else
            {
                MaterializedValues.AsSpan(valueStart, nonNullCount).CopyTo(values);
            }
        }

        RecordBatchAdvanced(recordsToRead, nonNullCount, topLevelRows);
        valuesRead = nonNullCount;
        return recordsToRead;
    }

    private TValue[]? _values;
    private readonly byte[]? _bytePayload;
    private readonly int[]? _byteOffsets;
    private readonly int _fixedLength;
    private readonly int _valueCount;
}
