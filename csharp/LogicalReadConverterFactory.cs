using System;

namespace ParquetSharpRust;

public class LogicalReadConverterFactory
{
    public LogicalReadConverterFactory() { }
    public static readonly LogicalReadConverterFactory Default = new LogicalReadConverterFactory();

    public virtual Delegate GetConverter<TLogical, TPhysical>(
        ColumnDescriptor columnDescriptor,
        ColumnChunkMetaData columnChunkMetaData)
    {
        if (columnDescriptor == null) throw new ArgumentNullException(nameof(columnDescriptor));
        if (columnChunkMetaData == null) throw new ArgumentNullException(nameof(columnChunkMetaData));
        if (typeof(TPhysical) == typeof(int)
            && (typeof(TLogical) == typeof(DateTime) || typeof(TLogical) == typeof(DateTime?))
            && columnDescriptor.LogicalType is not DateLogicalType)
            throw new NotSupportedException($"Logical type {typeof(TLogical)} requires a DATE logical annotation when read from INT32.");
        return LogicalRead<TLogical, TPhysical>.GetConverter(columnDescriptor, columnChunkMetaData);
    }

    public virtual Delegate GetDirectReader<TLogical, TPhysical>() =>
        LogicalRead<TLogical, TPhysical>.GetDirectReader();
}
