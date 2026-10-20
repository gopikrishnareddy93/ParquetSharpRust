using System;
using System.Collections.Generic;
using System.Text.Json;

namespace ParquetSharpRust;

public abstract class ColumnReader : IDisposable
{
    internal static ColumnReader Create(JsonElement data, ColumnDescriptor descriptor, int columnIndex)
    {
        descriptor.EnsureSupportedNesting();

        var valuesElement = data.GetProperty("values");
        var values = new object[valuesElement.GetArrayLength()];
        var elementType = descriptor.PhysicalType switch
        {
            PhysicalType.Boolean => typeof(bool),
            PhysicalType.Int32 => typeof(int),
            PhysicalType.Int64 => typeof(long),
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
            PhysicalType.Boolean => new ColumnReader<bool>(descriptor, columnIndex, elementType, values, definitions),
            PhysicalType.Int32 => new ColumnReader<int>(descriptor, columnIndex, elementType, values, definitions),
            PhysicalType.Int64 => new ColumnReader<long>(descriptor, columnIndex, elementType, values, definitions),
            PhysicalType.Float => new ColumnReader<float>(descriptor, columnIndex, elementType, values, definitions),
            PhysicalType.Double => new ColumnReader<double>(descriptor, columnIndex, elementType, values, definitions),
            PhysicalType.ByteArray or PhysicalType.FixedLenByteArray =>
                new ColumnReader<byte[]>(descriptor, columnIndex, elementType, values, definitions),
            _ => throw new NotSupportedException($"Unsupported physical reader type {descriptor.PhysicalType}.")
        };
        reader._repetitionLevels = repetitions;
        return reader;
    }

    protected ColumnReader(
        ColumnDescriptor descriptor,
        int columnIndex,
        Type elementType,
        object[] values,
        short[] definitionLevels)
    {
        ColumnDescriptor = descriptor;
        ColumnIndex = columnIndex;
        ElementType = elementType;
        _values = values;
        _definitionLevels = definitionLevels;
    }

    public ColumnDescriptor ColumnDescriptor { get; }
    public int ColumnIndex { get; }
    public Type ElementType { get; }
    public bool HasNext { get { ThrowIfDisposed(); return _recordIndex < _definitionLevels.Length; } }
    public PhysicalType Type => ColumnDescriptor.PhysicalType;
    public LogicalReadConverterFactory LogicalReadConverterFactory => ParquetSharpRust.LogicalReadConverterFactory.Default;
    public LogicalTypeFactory LogicalTypeFactory => ParquetSharpRust.LogicalTypeFactory.Default;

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
        }
        return rows;
    }

    public LogicalColumnReader LogicalReader(int bufferLength = 4096) =>
        LogicalReader(useNesting: false, bufferLength);

    public LogicalColumnReader LogicalReader(bool useNesting, int bufferLength = 4096)
    {
        ColumnDescriptor.EnsureSupportedNesting();
        return new LogicalColumnReader(this, bufferLength, useNesting);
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
        definitionLevel = _definitionLevels[_recordIndex++];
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

    private readonly object[] _values;
    private readonly short[] _definitionLevels;
    private short[] _repetitionLevels = Array.Empty<short>();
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
        short[] definitionLevels)
        : base(descriptor, columnIndex, elementType, values, definitionLevels) { }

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
        Span<short> definitionLevels,
        Span<short> repetitionLevels,
        Span<TValue> values,
        out long valuesRead)
    {
        ThrowIfDisposed();
        if (batchSize < 0 || batchSize > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(batchSize));
        var requested = (int)batchSize;
        if (values.Length < requested) throw new ArgumentException("The destination values span is smaller than batchSize.", nameof(values));
        if (!definitionLevels.IsEmpty && definitionLevels.Length < requested)
            throw new ArgumentException("The definition-level span is smaller than batchSize.", nameof(definitionLevels));
        if (!repetitionLevels.IsEmpty && repetitionLevels.Length < requested)
            throw new ArgumentException("The repetition-level span is smaller than batchSize.", nameof(repetitionLevels));

        var recordsRead = 0;
        var nonNullValuesRead = 0;
        while (recordsRead < requested && HasNext)
        {
            var repetition = PeekRepetitionLevel;
            var value = ReadNextValue(out var definitionLevel);
            if (!definitionLevels.IsEmpty) definitionLevels[recordsRead] = definitionLevel;
            if (!repetitionLevels.IsEmpty) repetitionLevels[recordsRead] = repetition;
            if (value != null) values[nonNullValuesRead++] = (TValue)value;
            ++recordsRead;
        }
        valuesRead = nonNullValuesRead;
        return recordsRead;
    }
}
