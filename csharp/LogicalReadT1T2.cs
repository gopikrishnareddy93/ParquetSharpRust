using System;

namespace ParquetSharpRust;

public static class LogicalRead<TLogical, TPhysical>
{
    public delegate void Converter(
        ReadOnlySpan<TPhysical> source,
        ReadOnlySpan<short> defLevels,
        Span<TLogical> destination,
        short definedLevel);

    public delegate long DirectReader(
        ColumnReader<TPhysical> columnReader,
        Span<TLogical> destination);

    public static Delegate GetConverter(
        ColumnDescriptor columnDescriptor,
        ColumnChunkMetaData columnChunkMetaData)
    {
        if (columnDescriptor == null) throw new ArgumentNullException(nameof(columnDescriptor));
        if (columnChunkMetaData == null) throw new ArgumentNullException(nameof(columnChunkMetaData));
        ValidateTypes(columnDescriptor);
        return (Converter)((source, defLevels, destination, definedLevel) =>
            Convert(source, defLevels, destination, definedLevel, columnDescriptor));
    }

    public static Delegate GetDirectReader() =>
        (DirectReader)((columnReader, destination) =>
        {
            if (columnReader == null) throw new ArgumentNullException(nameof(columnReader));
            ValidateTypes(columnReader.ColumnDescriptor);
            var physicalValues = new TPhysical[destination.Length];
            var definitionLevels = new short[destination.Length];
            var recordsRead = columnReader.ReadBatch(
                destination.Length, definitionLevels, default, physicalValues, out var valuesRead);
            Convert(
                physicalValues.AsSpan(0, checked((int)valuesRead)),
                definitionLevels.AsSpan(0, checked((int)recordsRead)),
                destination,
                columnReader.ColumnDescriptor.MaxDefinitionLevel,
                columnReader.ColumnDescriptor);
            return recordsRead;
        });

    private static void Convert(
        ReadOnlySpan<TPhysical> source,
        ReadOnlySpan<short> defLevels,
        Span<TLogical> destination,
        short definedLevel,
        ColumnDescriptor descriptor)
    {
        if (destination.Length < defLevels.Length)
            throw new ArgumentException("Destination is shorter than the definition levels.", nameof(destination));

        var sourceIndex = 0;
        for (var index = 0; index < defLevels.Length; ++index)
        {
            if (defLevels[index] != definedLevel)
            {
                destination[index] = default!;
                continue;
            }
            if ((uint)sourceIndex >= (uint)source.Length)
                throw new ArgumentException("Source contains fewer values than the defined levels.", nameof(source));
            destination[index] = LogicalValueConverter.Convert<TLogical>(source[sourceIndex++], descriptor);
        }
        if (sourceIndex != source.Length)
            throw new ArgumentException("Source contains values without corresponding defined levels.", nameof(source));
    }

    private static void ValidateTypes(ColumnDescriptor descriptor)
    {
        descriptor.ValidateTemporalType(typeof(TLogical));
        if (descriptor.Unit == TimeUnit.Nanos && descriptor.Logical is 5 or 6 && typeof(TPhysical) != typeof(long))
            throw new NotSupportedException("Nanosecond temporal values require INT64 physical storage.");
    }
}
