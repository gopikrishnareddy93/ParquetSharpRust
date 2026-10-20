using System;

namespace ParquetSharpRust;

public abstract class LogicalColumnStream<TSource> : IDisposable where TSource : class, IDisposable
{
    protected LogicalColumnStream(TSource source, ColumnDescriptor descriptor, int bufferLength)
    {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        ColumnDescriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
        if (bufferLength <= 0) throw new ArgumentOutOfRangeException(nameof(bufferLength));
        BufferLength = bufferLength;
        LogicalType = descriptor.LogicalType;
    }

    public TSource Source { get; }
    public ColumnDescriptor ColumnDescriptor { get; }
    public int BufferLength { get; }
    public LogicalType LogicalType { get; }

    public virtual void Dispose() { _disposed = true; }

    protected void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(GetType().Name);
    }

    private bool _disposed;
}
