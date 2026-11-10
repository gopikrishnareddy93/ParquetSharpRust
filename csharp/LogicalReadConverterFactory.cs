using System;

namespace ParquetSharpRust;

public sealed class LogicalReadConverterFactory
{
    public LogicalReadConverterFactory() { }
    public static readonly LogicalReadConverterFactory Default = new LogicalReadConverterFactory();

    public Delegate GetConverter<TLogical, TPhysical>(
        ColumnDescriptor columnDescriptor,
        ColumnChunkMetaData columnChunkMetaData)
    {
        if (columnDescriptor == null) throw new ArgumentNullException(nameof(columnDescriptor));
        if (columnChunkMetaData == null) throw new ArgumentNullException(nameof(columnChunkMetaData));
        return LogicalRead<TLogical, TPhysical>.GetConverter(columnDescriptor, columnChunkMetaData);
    }

    public Delegate GetDirectReader<TLogical, TPhysical>() =>
        LogicalRead<TLogical, TPhysical>.GetDirectReader();
}
