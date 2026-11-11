using System;
using System.IO;

namespace ParquetSharpRust.IO;

public sealed class BufferOutputStream : OutputStream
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

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsBuffer) _buffer.Dispose();
        base.Dispose();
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
        : this(buffer, ownsBuffer, new BufferStream())
    {
    }

    private BufferOutputStream(ResizableBuffer buffer, bool ownsBuffer, BufferStream stream)
        : base(stream, leaveOpen: true)
    {
        _buffer = buffer;
        _ownsBuffer = ownsBuffer;
        buffer.Resize(0);
        stream.Owner = this;
    }

    private sealed class BufferStream : Stream
    {
        internal BufferOutputStream? Owner;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => Owner!.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Owner!.Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => Owner!.Write(buffer);
    }
}
