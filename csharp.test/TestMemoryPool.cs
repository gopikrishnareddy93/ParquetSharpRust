using System;
using System.IO;
using Xunit;

namespace ParquetSharpRust.Test;

[CollectionDefinition("Managed memory pool", DisableParallelization = true)]
public sealed class ManagedMemoryPoolCollection
{
}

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

    [Fact]
    public void NativeMemoryCountersTrackRustHeapAllocationsAndPeakReset()
    {
        MemoryPool.ResetNativePeakMemory();
        var liveBefore = MemoryPool.NativeBytesAllocated;

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
                   stream,
                   new Column[] { new Column<int>("id"), new Column<string>("label") },
                   leaveOpen: true))
        {
            using var rowGroup = writer.AppendRowGroup();
            using (var col0 = rowGroup.NextColumn().LogicalWriter<int>())
                col0.WriteBatch(new[] { 1, 2, 3, 4 });
            using (var col1 = rowGroup.NextColumn().LogicalWriter<string>())
                col1.WriteBatch(new[] { "alpha", "beta", "gamma", "delta" });
            Assert.True(MemoryPool.NativeBytesAllocated > liveBefore);
            Assert.True(MemoryPool.NativeMaxMemory >= MemoryPool.NativeBytesAllocated);
            writer.Close();
        }

        var peakDuringWrite = MemoryPool.NativeMaxMemory;
        Assert.True(peakDuringWrite > liveBefore);

        MemoryPool.ResetNativePeakMemory();
        Assert.True(MemoryPool.NativeMaxMemory <= peakDuringWrite);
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
