using System;
using System.IO;
using Xunit;

namespace ParquetSharpRust.Test;

[Collection("Managed memory pool")]
public sealed class TestMemoryPool
{
    [Fact]
    public void ReaderUsesConfiguredBufferSizeAndReturnsTemporaryMemory()
    {
        using var properties = ReaderProperties.WithMemoryPool(MemoryPool.GetDefaultMemoryPool());
        properties.BufferSize = 3;
        using var stream = new ReadTrackingStream(new byte[128]);

        Assert.Throws<ParquetException>(() =>
            new ParquetFileReader(stream, properties, leaveOpen: true));

        Assert.InRange(stream.MaximumReadRequest, 1, 3);
    }

    [Fact]
    public void DefaultAndSystemMemoryPoolsShareTheirCounters()
    {
        Assert.Same(MemoryPool.GetDefaultMemoryPool(), MemoryPool.SystemMemoryPool());
        Assert.Equal("system", MemoryPool.GetDefaultMemoryPool().BackendName);
        Assert.True(MemoryPool.GetDefaultMemoryPool().MaxMemory >=
                    MemoryPool.GetDefaultMemoryPool().BytesAllocated);
    }

    private sealed class ReadTrackingStream : MemoryStream
    {
        internal ReadTrackingStream(byte[] data) : base(data) { }

        internal int MaximumReadRequest { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            MaximumReadRequest = Math.Max(MaximumReadRequest, count);
            return base.Read(buffer, offset, count);
        }
    }
}
