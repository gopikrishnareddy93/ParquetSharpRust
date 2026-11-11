using System;
using System.IO;

namespace ParquetSharpRust.IO;

public sealed class BufferReader : RandomAccessFile
{
    public BufferReader(Buffer buffer)
        : base(new BufferStream(buffer ?? throw new ArgumentNullException(nameof(buffer))), leaveOpen: false)
    {
        _buffer = buffer;
        _ = buffer.Size;
    }

    public override long Length
    {
        get
        {
            ThrowIfDisposed();
            return _buffer.Size;
        }
    }

    public override int ReadAt(long position, Span<byte> destination)
    {
        ThrowIfDisposed();
        return _buffer.ReadAt(position, destination);
    }

    public override void Dispose()
    {
        _disposed = true;
        base.Dispose();
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(BufferReader));
    }

    private readonly Buffer _buffer;
    private bool _disposed;

    private sealed class BufferStream : Stream
    {
        internal BufferStream(Buffer buffer) => _buffer = buffer;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _buffer.Size;
        public override long Position
        {
            get => _position;
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
                _position = value;
            }
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            if (offset > buffer.Length - count) throw new ArgumentException("Offset and count exceed the buffer length.");
            return Read(buffer.AsSpan(offset, count));
        }

        public override int Read(Span<byte> buffer)
        {
            var bytesRead = _buffer.ReadAt(_position, buffer);
            _position += bytesRead;
            return bytesRead;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            var target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => checked(_position + offset),
                SeekOrigin.End => checked(_buffer.Size + offset),
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            if (target < 0) throw new IOException("An attempt was made to move the position before the beginning of the stream.");
            _position = target;
            return _position;
        }

        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private readonly Buffer _buffer;
        private long _position;
    }
}
