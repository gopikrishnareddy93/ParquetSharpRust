using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace ParquetSharpRust;

public class LogicalColumnReader : LogicalColumnStream<ColumnReader>
{
    internal LogicalColumnReader(ColumnReader reader, int bufferLength, bool useNesting = false)
        : base(reader, reader.ColumnDescriptor, bufferLength)
    {
        _useNesting = useNesting;
    }

    [UnconditionalSuppressMessage("AOT", "IL3050:Calling members annotated with 'RequiresDynamicCodeAttribute' may break functionality when AOT compiling.",
        Justification = "All standard scalar and nullable Parquet types are instantiated directly via static branches; MakeGenericType is only a fallback for nested or custom element types.")]
    internal static LogicalColumnReader Create(ColumnReader reader, Type elementType, int bufferLength)
    {
        if (elementType == typeof(bool)) return new LogicalColumnReader<bool>(reader, bufferLength);
        if (elementType == typeof(bool?)) return new LogicalColumnReader<bool?>(reader, bufferLength);
        if (elementType == typeof(sbyte)) return new LogicalColumnReader<sbyte>(reader, bufferLength);
        if (elementType == typeof(sbyte?)) return new LogicalColumnReader<sbyte?>(reader, bufferLength);
        if (elementType == typeof(byte)) return new LogicalColumnReader<byte>(reader, bufferLength);
        if (elementType == typeof(byte?)) return new LogicalColumnReader<byte?>(reader, bufferLength);
        if (elementType == typeof(short)) return new LogicalColumnReader<short>(reader, bufferLength);
        if (elementType == typeof(short?)) return new LogicalColumnReader<short?>(reader, bufferLength);
        if (elementType == typeof(ushort)) return new LogicalColumnReader<ushort>(reader, bufferLength);
        if (elementType == typeof(ushort?)) return new LogicalColumnReader<ushort?>(reader, bufferLength);
        if (elementType == typeof(int)) return new LogicalColumnReader<int>(reader, bufferLength);
        if (elementType == typeof(int?)) return new LogicalColumnReader<int?>(reader, bufferLength);
        if (elementType == typeof(uint)) return new LogicalColumnReader<uint>(reader, bufferLength);
        if (elementType == typeof(uint?)) return new LogicalColumnReader<uint?>(reader, bufferLength);
        if (elementType == typeof(long)) return new LogicalColumnReader<long>(reader, bufferLength);
        if (elementType == typeof(long?)) return new LogicalColumnReader<long?>(reader, bufferLength);
        if (elementType == typeof(ulong)) return new LogicalColumnReader<ulong>(reader, bufferLength);
        if (elementType == typeof(ulong?)) return new LogicalColumnReader<ulong?>(reader, bufferLength);
        if (elementType == typeof(Int96)) return new LogicalColumnReader<Int96>(reader, bufferLength);
        if (elementType == typeof(Int96?)) return new LogicalColumnReader<Int96?>(reader, bufferLength);
        if (elementType == typeof(float)) return new LogicalColumnReader<float>(reader, bufferLength);
        if (elementType == typeof(float?)) return new LogicalColumnReader<float?>(reader, bufferLength);
        if (elementType == typeof(double)) return new LogicalColumnReader<double>(reader, bufferLength);
        if (elementType == typeof(double?)) return new LogicalColumnReader<double?>(reader, bufferLength);
        if (elementType == typeof(Half)) return new LogicalColumnReader<Half>(reader, bufferLength);
        if (elementType == typeof(Half?)) return new LogicalColumnReader<Half?>(reader, bufferLength);
        if (elementType == typeof(string)) return new LogicalColumnReader<string>(reader, bufferLength);
        if (elementType == typeof(byte[])) return new LogicalColumnReader<byte[]>(reader, bufferLength);
        if (elementType == typeof(ByteArray)) return new LogicalColumnReader<ByteArray>(reader, bufferLength);
        if (elementType == typeof(ByteArray?)) return new LogicalColumnReader<ByteArray?>(reader, bufferLength);
        if (elementType == typeof(FixedLenByteArray)) return new LogicalColumnReader<FixedLenByteArray>(reader, bufferLength);
        if (elementType == typeof(FixedLenByteArray?)) return new LogicalColumnReader<FixedLenByteArray?>(reader, bufferLength);
        if (elementType == typeof(Guid)) return new LogicalColumnReader<Guid>(reader, bufferLength);
        if (elementType == typeof(Guid?)) return new LogicalColumnReader<Guid?>(reader, bufferLength);
        if (elementType == typeof(decimal)) return new LogicalColumnReader<decimal>(reader, bufferLength);
        if (elementType == typeof(decimal?)) return new LogicalColumnReader<decimal?>(reader, bufferLength);
        if (elementType == typeof(Date)) return new LogicalColumnReader<Date>(reader, bufferLength);
        if (elementType == typeof(Date?)) return new LogicalColumnReader<Date?>(reader, bufferLength);
        if (elementType == typeof(DateTime)) return new LogicalColumnReader<DateTime>(reader, bufferLength);
        if (elementType == typeof(DateTime?)) return new LogicalColumnReader<DateTime?>(reader, bufferLength);
        if (elementType == typeof(DateTimeNanos)) return new LogicalColumnReader<DateTimeNanos>(reader, bufferLength);
        if (elementType == typeof(DateTimeNanos?)) return new LogicalColumnReader<DateTimeNanos?>(reader, bufferLength);
        if (elementType == typeof(TimeSpan)) return new LogicalColumnReader<TimeSpan>(reader, bufferLength);
        if (elementType == typeof(TimeSpan?)) return new LogicalColumnReader<TimeSpan?>(reader, bufferLength);
        if (elementType == typeof(TimeSpanNanos)) return new LogicalColumnReader<TimeSpanNanos>(reader, bufferLength);
        if (elementType == typeof(TimeSpanNanos?)) return new LogicalColumnReader<TimeSpanNanos?>(reader, bufferLength);
        if (elementType == typeof(DateOnly)) return new LogicalColumnReader<DateOnly>(reader, bufferLength);
        if (elementType == typeof(DateOnly?)) return new LogicalColumnReader<DateOnly?>(reader, bufferLength);
        if (elementType == typeof(TimeOnly)) return new LogicalColumnReader<TimeOnly>(reader, bufferLength);
        if (elementType == typeof(TimeOnly?)) return new LogicalColumnReader<TimeOnly?>(reader, bufferLength);

        return (LogicalColumnReader)Activator.CreateInstance(
            typeof(LogicalColumnReader<>).MakeGenericType(elementType),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: new object[] { reader, bufferLength },
            culture: null)!;
    }

    public virtual TReturn Apply<TReturn>(ILogicalColumnReaderVisitor<TReturn> visitor)
    {
        ThrowIfDisposed();
        if (visitor == null) throw new ArgumentNullException(nameof(visitor));
        var elementType = ColumnDescriptor.GetSystemTypes(
            Source.LogicalTypeFactory ?? LogicalTypeFactory.Default, null, _useNesting).Item3;
        var reader = Create(Source, elementType, BufferLength);
        return reader.Apply(visitor);
    }

    public long Skip(long numRowsToSkip)
    {
        ThrowIfDisposed();
        return Source.Skip(numRowsToSkip);
    }

    public bool HasNext
    {
        get { ThrowIfDisposed(); return Source.HasNext; }
    }

    private readonly bool _useNesting;
}

public sealed class LogicalColumnReader<TElement> : LogicalColumnReader, IEnumerable<TElement>
{
    internal LogicalColumnReader(ColumnReader reader, int bufferLength) : base(reader, bufferLength)
    {
        ColumnDescriptor.ValidateTemporalType(typeof(TElement));
        if (ColumnDescriptor.SchemaNode.Parent?.Parent != null)
            _nested = new NestedValue(ColumnDescriptor, typeof(TElement));
    }

    public new long Skip(long numRowsToSkip) => base.Skip(numRowsToSkip);

    public new bool HasNext => base.HasNext;

    public override TReturn Apply<TReturn>(ILogicalColumnReaderVisitor<TReturn> visitor)
    {
        ThrowIfDisposed();
        if (visitor == null) throw new ArgumentNullException(nameof(visitor));
        return visitor.OnLogicalColumnReader(this);
    }

    public TElement[] ReadAll(int rows)
    {
        if (rows < 0) throw new ArgumentOutOfRangeException(nameof(rows));
        var values = new TElement[rows];
        var count = ReadBatch(values.AsSpan());
        return count == rows ? values : values.AsSpan(0, count).ToArray();
    }

    public int ReadBatch(TElement[] destination, int start, int length)
    {
        if (destination == null) throw new ArgumentNullException(nameof(destination));
        return ReadBatch(destination.AsSpan(start, length));
    }

    public int ReadBatch(Span<TElement> destination)
    {
        ThrowIfDisposed();
        var count = 0;
        while (count < destination.Length && HasNext)
        {
            destination[count++] = ReadValue();
        }
        return count;
    }

    public IEnumerator<TElement> GetEnumerator()
    {
        while (HasNext)
        {
            yield return ReadValue();
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private TElement ReadValue()
    {
        if (_nested != null) return (TElement)_nested.Read(Source)!;
        return LogicalValueConverter.Convert<TElement>(Source.ReadNextValue(out _), ColumnDescriptor);
    }

    private readonly NestedValue? _nested;
}
