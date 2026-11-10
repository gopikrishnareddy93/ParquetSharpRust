using System;

namespace ParquetSharpRust.IO;

public sealed class BufferReader : IDisposable
{
    public BufferReader(Buffer buffer)
    {
        _buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
        _ = buffer.Size;
    }

    public long Length
    {
        get
        {
            ThrowIfDisposed();
            return _buffer.Size;
        }
    }

    public int ReadAt(long position, Span<byte> destination)
    {
        ThrowIfDisposed();
        return _buffer.ReadAt(position, destination);
    }

    public void Dispose()
    {
        _disposed = true;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(BufferReader));
    }

    private readonly Buffer _buffer;
    private bool _disposed;
}
