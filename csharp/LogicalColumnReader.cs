using System;
using System.Collections;
using System.Collections.Generic;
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

    public virtual TReturn Apply<TReturn>(ILogicalColumnReaderVisitor<TReturn> visitor)
    {
        ThrowIfDisposed();
        if (visitor == null) throw new ArgumentNullException(nameof(visitor));
        var elementType = ColumnDescriptor.GetSystemTypes(
            Source.LogicalTypeFactory ?? LogicalTypeFactory.Default, null, _useNesting).Item3;
        var readerType = typeof(LogicalColumnReader<>).MakeGenericType(elementType);
        var reader = (LogicalColumnReader)Activator.CreateInstance(
            readerType,
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: new object[] { Source, BufferLength },
            culture: null)!;
        var visit = typeof(ILogicalColumnReaderVisitor<TReturn>)
            .GetMethod(nameof(ILogicalColumnReaderVisitor<TReturn>.OnLogicalColumnReader))!
            .MakeGenericMethod(elementType);
        try
        {
            return (TReturn)visit.Invoke(visitor, new object[] { reader })!;
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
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
