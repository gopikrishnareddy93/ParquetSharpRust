using System;
using System.IO;

namespace ParquetSharpRust.IO;

public sealed class BufferOutputStream : IDisposable
{
    public BufferOutputStream()
        : this(new ResizableBuffer(0), ownsBuffer: true)
    {
    }

    public BufferOutputStream(ResizableBuffer resizableBuffer)
        : this(resizableBuffer ?? throw new ArgumentNullException(nameof(resizableBuffer)), ownsBuffer: false)
    {
    }

    public BufferOutputStream(MemoryPool memoryPool)
        : this(new ResizableBuffer(0, memoryPool), ownsBuffer: true)
    {
    }

    public Buffer Finish()
    {
        ThrowIfNotWritable();
        _finished = true;
        _ownsBuffer = false;
        return _buffer;
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        ThrowIfNotWritable();
        _buffer.WriteAt(_position, data);
        _position += data.Length;
    }

    public void Write(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (offset > buffer.Length - count) throw new ArgumentException("Offset and count exceed the buffer length.");
        Write(buffer.AsSpan(offset, count));
    }

    public void Flush()
    {
        ThrowIfNotWritable();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsBuffer) _buffer.Dispose();
    }

    private void ThrowIfNotWritable()
    {
        if (_disposed || _finished) throw new ObjectDisposedException(nameof(BufferOutputStream));
    }

    private readonly ResizableBuffer _buffer;
    private bool _ownsBuffer;
    private long _position;
    private bool _finished;
    private bool _disposed;

    private BufferOutputStream(ResizableBuffer buffer, bool ownsBuffer)
    {
        _buffer = buffer;
        _ownsBuffer = ownsBuffer;
        buffer.Resize(0);
    }
}
