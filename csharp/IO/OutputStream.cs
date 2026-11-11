using System;
using System.IO;
using System.Threading;

namespace ParquetSharpRust.IO;

public class OutputStream : IDisposable
{
    public OutputStream(Stream stream, bool leaveOpen = false)
    {
        Stream = stream ?? throw new ArgumentNullException(nameof(stream));
        if (!stream.CanWrite) throw new ArgumentException("The output stream must be writable.", nameof(stream));
        LeaveOpen = leaveOpen;
    }

    public Stream Stream { get; }
    public bool LeaveOpen { get; }

    public virtual void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0 && !LeaveOpen) Stream.Dispose();
    }

    private int _disposed;
}

public sealed class ManagedOutputStream : OutputStream
{
    public ManagedOutputStream(Stream stream) : base(stream) { }
    public ManagedOutputStream(Stream stream, bool leaveOpen) : base(stream, leaveOpen) { }
}
