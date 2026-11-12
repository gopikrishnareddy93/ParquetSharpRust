using System;

namespace ParquetSharpRust;

public class LogicalWriteConverterFactory
{
    public LogicalWriteConverterFactory()
    {
    }

    public static readonly LogicalWriteConverterFactory Default = new LogicalWriteConverterFactory();

    public virtual Delegate GetConverter<TLogical, TPhysical>(ColumnDescriptor columnDescriptor, ByteBuffer? byteBuffer) =>
        LogicalWrite<TLogical, TPhysical>.GetConverter(columnDescriptor, byteBuffer!);
}

public static class LogicalWrite<TLogical, TPhysical>
{
    public delegate void Converter(ReadOnlySpan<TLogical> source, Span<short> defLevels, Span<TPhysical> destination, short nullLevel);

    public static Delegate GetConverter(ColumnDescriptor columnDescriptor, ByteBuffer byteBuffer)
    {
        if (columnDescriptor == null) throw new ArgumentNullException(nameof(columnDescriptor));
        if (byteBuffer == null) throw new ArgumentNullException(nameof(byteBuffer));
        columnDescriptor.ValidateTemporalType(typeof(TLogical));
        if (columnDescriptor.Unit == TimeUnit.Nanos && columnDescriptor.Logical is 5 or 6 && typeof(TPhysical) != typeof(long))
            throw new NotSupportedException("Nanosecond temporal values require INT64 physical storage.");
        return (Converter)((source, defLevels, destination, nullLevel) =>
            ConvertBatch(source, defLevels, destination, nullLevel, columnDescriptor, byteBuffer));
    }

    private static void ConvertBatch(ReadOnlySpan<TLogical> source, Span<short> defLevels, Span<TPhysical> destination, short nullLevel,
        ColumnDescriptor descriptor, ByteBuffer buffer)
    {
        if (defLevels.IsEmpty && !descriptor.Nullable)
        {
            if (destination.Length < source.Length)
                throw new ArgumentException("Value destination is shorter than the number of defined values.", nameof(destination));
            for (var index = 0; index < source.Length; ++index)
            {
                object? value = source[index];
                if (value == null)
                    throw new ArgumentException("Null supplied for a required column.");
                destination[index] = LogicalWrite.ConvertValue<TLogical, TPhysical>(value, descriptor, buffer);
            }
            return;
        }

        var nullableInput = !typeof(TLogical).IsValueType || Nullable.GetUnderlyingType(typeof(TLogical)) != null;
        if (nullableInput && defLevels.Length < source.Length)
            throw new ArgumentException("Definition-level destination is shorter than the source.", nameof(defLevels));
        if (!nullableInput && !defLevels.IsEmpty && defLevels.Length < source.Length)
            throw new ArgumentException("Definition-level destination is shorter than the source.", nameof(defLevels));

        var valueCount = 0;
        for (var index = 0; index < source.Length; ++index)
            if (source[index] is not null) ++valueCount;
        if (destination.Length < valueCount)
            throw new ArgumentException("Value destination is shorter than the number of defined values.", nameof(destination));

        var destinationIndex = 0;
        for (var index = 0; index < source.Length; ++index)
        {
            object? value = source[index];
            if (value == null)
            {
                defLevels[index] = nullLevel;
                continue;
            }
            if (!defLevels.IsEmpty) defLevels[index] = checked((short)(nullLevel + 1));
            destination[destinationIndex++] = LogicalWrite.ConvertValue<TLogical, TPhysical>(value, descriptor, buffer);
        }
    }
}
