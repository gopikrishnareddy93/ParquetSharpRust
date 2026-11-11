using System;
using System.IO;

namespace ParquetSharpRust.IO;

public class RandomAccessFile : IDisposable
{
    public RandomAccessFile(string path)
        : this(new FileStream(
            path ?? throw new ArgumentNullException(nameof(path)),
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read), leaveOpen: false)
    {
    }

    public RandomAccessFile(Stream stream, bool leaveOpen = false)
    {
        Stream = stream ?? throw new ArgumentNullException(nameof(stream));
        if (!stream.CanRead || !stream.CanSeek)
            throw new ArgumentException("The input stream must be readable and seekable.", nameof(stream));
        LeaveOpen = leaveOpen;
    }

    public Stream Stream { get; }
    public bool LeaveOpen { get; }
    public virtual long Length
    {
        get
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                return Stream.Length;
            }
        }
    }

    public virtual int ReadAt(long position, Span<byte> destination)
    {
        if (position < 0) throw new ArgumentOutOfRangeException(nameof(position));
        lock (_gate)
        {
            ThrowIfDisposed();
            Stream.Position = position;
            return Stream.Read(destination);
        }
    }

    public virtual void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (!LeaveOpen) Stream.Dispose();
        }
    }

    internal byte[] ReadAllBytes()
    {
        var length = Length;
        if (length > int.MaxValue) throw new IOException("The input file exceeds the managed size limit.");
        var data = new byte[(int)length];
        var offset = 0;
        while (offset < data.Length)
        {
            var bytesRead = ReadAt(offset, data.AsSpan(offset));
            if (bytesRead == 0) break;
            offset += bytesRead;
        }
        if (offset != data.Length) Array.Resize(ref data, offset);
        return data;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(RandomAccessFile));
    }

    private readonly object _gate = new();
    private bool _disposed;
}

public sealed class ManagedRandomAccessFile : RandomAccessFile
{
    public ManagedRandomAccessFile(Stream stream) : base(stream) { }
    public ManagedRandomAccessFile(Stream stream, bool leaveOpen) : base(stream, leaveOpen) { }
}
