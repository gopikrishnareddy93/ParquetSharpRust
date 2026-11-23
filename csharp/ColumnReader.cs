using System;
using System.Collections.Generic;
using System.Text.Json;

namespace ParquetSharpRust;

public abstract class ColumnReader : IDisposable
{
    internal static ColumnReader Create(
        JsonElement data,
        ColumnDescriptor descriptor,
        int columnIndex,
        LogicalTypeFactory? logicalTypeFactory = null,
        LogicalReadConverterFactory? logicalReadConverterFactory = null,
        ParquetFileReader? fileReader = null,
        int rowGroupIndex = 0)
    {
        descriptor.EnsureSupportedNesting();

        var valuesElement = data.GetProperty("values");
        var values = new object[valuesElement.GetArrayLength()];
        var elementType = descriptor.PhysicalType switch
        {
            PhysicalType.Boolean => typeof(bool),
            PhysicalType.Int32 => typeof(int),
            PhysicalType.Int64 => typeof(long),
            PhysicalType.Int96 => typeof(Int96),
            PhysicalType.Float => typeof(float),
            PhysicalType.Double => typeof(double),
            PhysicalType.ByteArray or PhysicalType.FixedLenByteArray => typeof(byte[]),
            _ => throw new NotSupportedException($"Unsupported physical reader type {descriptor.PhysicalType}.")
        };

        var index = 0;
        foreach (var item in valuesElement.EnumerateArray())
        {
            values[index++] = descriptor.PhysicalType switch
            {
                PhysicalType.Boolean => item.GetBoolean(),
                PhysicalType.Int32 => item.GetInt32(),
                PhysicalType.Int64 => item.GetInt64(),
                PhysicalType.Int96 => ReadInt96(item),
                PhysicalType.Float => item.ValueKind == JsonValueKind.String
                    ? float.Parse(item.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
                    : item.GetSingle(),
                PhysicalType.Double => item.ValueKind == JsonValueKind.String
                    ? double.Parse(item.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
                    : item.GetDouble(),
                PhysicalType.ByteArray or PhysicalType.FixedLenByteArray => ReadBytes(item),
                _ => throw new NotSupportedException($"Unsupported physical reader type {descriptor.PhysicalType}.")
            };
        }

        var recordCount = data.GetProperty("recordCount").GetInt32();
        var definitions = new short[recordCount];
        var levels = data.GetProperty("definitionLevels");
        if (levels.ValueKind == JsonValueKind.Array)
        {
            index = 0;
            foreach (var level in levels.EnumerateArray()) definitions[index++] = level.GetInt16();
        }
        else
        {
            Array.Fill(definitions, descriptor.MaxDefinitionLevel);
        }
        var repetitions = new short[recordCount];
        if (data.TryGetProperty("repetitionLevels", out var repLevels) && repLevels.ValueKind == JsonValueKind.Array)
        {
            index = 0;
            foreach (var level in repLevels.EnumerateArray()) repetitions[index++] = level.GetInt16();
        }

        ColumnReader reader = descriptor.PhysicalType switch
        {
            PhysicalType.Boolean => new ColumnReader<bool>(descriptor, columnIndex, elementType, values, definitions, logicalTypeFactory, logicalReadConverterFactory),
            PhysicalType.Int32 => new ColumnReader<int>(descriptor, columnIndex, elementType, values, definitions, logicalTypeFactory, logicalReadConverterFactory),
            PhysicalType.Int64 => new ColumnReader<long>(descriptor, columnIndex, elementType, values, definitions, logicalTypeFactory, logicalReadConverterFactory),
            PhysicalType.Int96 => new ColumnReader<Int96>(descriptor, columnIndex, elementType, values, definitions, logicalTypeFactory, logicalReadConverterFactory),
            PhysicalType.Float => new ColumnReader<float>(descriptor, columnIndex, elementType, values, definitions, logicalTypeFactory, logicalReadConverterFactory),
            PhysicalType.Double => new ColumnReader<double>(descriptor, columnIndex, elementType, values, definitions, logicalTypeFactory, logicalReadConverterFactory),
            PhysicalType.ByteArray or PhysicalType.FixedLenByteArray =>
                new ColumnReader<byte[]>(descriptor, columnIndex, elementType, values, definitions, logicalTypeFactory, logicalReadConverterFactory),
            _ => throw new NotSupportedException($"Unsupported physical reader type {descriptor.PhysicalType}.")
        };
        reader._repetitionLevels = repetitions;
        reader._fileReader = fileReader;
        reader._rowGroupIndex = rowGroupIndex;
        return reader;
    }

    protected ColumnReader(
        ColumnDescriptor descriptor,
        int columnIndex,
        Type elementType,
        object[] values,
        short[] definitionLevels,
        LogicalTypeFactory? logicalTypeFactory = null,
        LogicalReadConverterFactory? logicalReadConverterFactory = null)
    {
        ColumnDescriptor = descriptor;
        ColumnIndex = columnIndex;
        ElementType = elementType;
        _values = values;
        _definitionLevels = definitionLevels;
        LogicalTypeFactory = logicalTypeFactory ?? ParquetSharpRust.LogicalTypeFactory.Default;
        LogicalReadConverterFactory = logicalReadConverterFactory ?? ParquetSharpRust.LogicalReadConverterFactory.Default;
    }

    public ColumnDescriptor ColumnDescriptor { get; }
    public int ColumnIndex { get; }
    public Type ElementType { get; }
    public bool HasNext { get { ThrowIfDisposed(); return _recordIndex < _definitionLevels.Length; } }
    public PhysicalType Type => ColumnDescriptor.PhysicalType;
    public LogicalReadConverterFactory LogicalReadConverterFactory { get; }
    public LogicalTypeFactory LogicalTypeFactory { get; }

    public abstract TReturn Apply<TReturn>(IColumnReaderVisitor<TReturn> visitor);

    public long Skip(long numRowsToSkip)
    {
        ThrowIfDisposed();
        if (numRowsToSkip < 0) throw new ArgumentOutOfRangeException(nameof(numRowsToSkip));
        long rows = 0;
        while (rows < numRowsToSkip && HasNext)
        {
            do
            {
                if (IsDefined(_definitionLevels[_recordIndex++])) ++_valueIndex;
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
        return (LogicalColumnReader)Activator.CreateInstance(
            typeof(LogicalColumnReader<>).MakeGenericType(elementType),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            binder: null,
            args: new object[] { this, bufferLength },
            culture: null)!;
    }

    public LogicalColumnReader<TElement> LogicalReader<TElement>(int bufferLength = 4096) =>
        new LogicalColumnReader<TElement>(this, bufferLength);

    public LogicalColumnReader<TElement> LogicalReaderOverride<TElement>(int bufferLength = 4096) =>
        new LogicalColumnReader<TElement>(this, bufferLength);

    public virtual void Dispose() => _disposed = true;

    internal bool IsDefined(short level) => ColumnDescriptor.MaxDefinitionLevel == 0 ||
        level == ColumnDescriptor.MaxDefinitionLevel;

    internal short PeekDefinitionLevel => _definitionLevels[_recordIndex];
    internal short PeekRepetitionLevel => _repetitionLevels[_recordIndex];

    internal object? ReadNextValue(out short definitionLevel)
    {
        ThrowIfDisposed();
        if (_recordIndex == _definitionLevels.Length) throw new InvalidOperationException("The column reader has no more values.");
        var recordIndex = _recordIndex++;
        if (_repetitionLevels.Length == 0 || _repetitionLevels[recordIndex] == 0)
        {
            ++_rowsRead;
            _fileReader?.OnColumnRowsRead(_rowGroupIndex, _rowsRead);
        }
        definitionLevel = _definitionLevels[recordIndex];
        if (!IsDefined(definitionLevel)) return null;
        return _values[_valueIndex++];
    }

    internal void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ColumnReader));
    }

    private static byte[] ReadBytes(JsonElement element)
    {
        var bytes = new byte[element.GetArrayLength()];
        var index = 0;
        foreach (var value in element.EnumerateArray()) bytes[index++] = value.GetByte();
        return bytes;
    }

    private static Int96 ReadInt96(JsonElement element)
    {
        return new Int96(element[0].GetInt32(), element[1].GetInt32(), element[2].GetInt32());
    }

    private readonly object[] _values;
    private readonly short[] _definitionLevels;
    private short[] _repetitionLevels = Array.Empty<short>();
    private ParquetFileReader? _fileReader;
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
        object[] values,
        short[] definitionLevels,
        LogicalTypeFactory? logicalTypeFactory = null,
        LogicalReadConverterFactory? logicalReadConverterFactory = null)
        : base(descriptor, columnIndex, elementType, values, definitionLevels, logicalTypeFactory, logicalReadConverterFactory) { }

    public new Type ElementType => base.ElementType;

    public new long Skip(long numRowsToSkip) => base.Skip(numRowsToSkip);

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

        var recordsRead = 0;
        var nonNullValuesRead = 0;
        while (recordsRead < requested && HasNext)
        {
            var repetition = PeekRepetitionLevel;
            var value = ReadNextValue(out var definitionLevel);
            if (!defLevels.IsEmpty) defLevels[recordsRead] = definitionLevel;
            if (!repLevels.IsEmpty) repLevels[recordsRead] = repetition;
            if (value != null) values[nonNullValuesRead++] = (TValue)value;
            ++recordsRead;
        }
        valuesRead = nonNullValuesRead;
        return recordsRead;
    }
}
