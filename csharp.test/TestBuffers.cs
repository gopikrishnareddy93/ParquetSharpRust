using System;
using System.Runtime.InteropServices;
using ParquetSharpRust.IO;
using Xunit;

namespace ParquetSharpRust.Test;

[Collection("Managed memory pool")]
public sealed class TestBuffers
{
    [Fact]
    public void BufferWrapsExternalMemoryWithoutTakingOwnership()
    {
        var pointer = Marshal.AllocHGlobal(3);
        try
        {
            Marshal.Copy(new byte[] { 4, 5, 6 }, 0, pointer, 3);
            using (var buffer = new ParquetSharpRust.IO.Buffer(pointer, 3))
            {
                Assert.Equal(3, buffer.Size);
                Assert.Equal(3, buffer.Capacity);
                Assert.Equal(new byte[] { 4, 5, 6 }, buffer.ToArray());
                Assert.Equal(pointer, buffer.Data);
                Assert.Equal(pointer, buffer.MutableData);
            }

            var remainsOwned = new byte[3];
            Marshal.Copy(pointer, remainsOwned, 0, remainsOwned.Length);
            Assert.Equal(new byte[] { 4, 5, 6 }, remainsOwned);
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    [Fact]
    public void ResizableBufferTracksSizeAndCapacity()
    {
        using var buffer = new ResizableBuffer(2);
        Assert.Equal(2, buffer.Size);
        Assert.Equal(2, buffer.Capacity);
        Assert.Equal(new byte[] { 0, 0 }, buffer.ToArray());

        buffer.Resize(5);
        Assert.Equal(5, buffer.Size);
        Assert.True(buffer.Capacity >= buffer.Size);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0 }, buffer.ToArray());
        buffer.Resize(1);
        Assert.Equal(new byte[] { 0 }, buffer.ToArray());
        buffer.Resize(4);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, buffer.ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Resize(-1));
    }

    [Fact]
    public void ResizableBufferReturnsPooledStorageWhenDisposed()
    {
        var memoryPool = MemoryPool.GetDefaultMemoryPool();
        var bytesAllocated = memoryPool.BytesAllocated;
        var buffer = new ResizableBuffer(4, memoryPool);
        Assert.True(memoryPool.BytesAllocated > bytesAllocated);

        buffer.Resize(64);
        Assert.True(memoryPool.BytesAllocated > bytesAllocated);
        buffer.Dispose();

        Assert.Equal(bytesAllocated, memoryPool.BytesAllocated);
    }

    [Fact]
    public void BufferOutputStreamWritesAndFinishTransfersBuffer()
    {
        var output = new BufferOutputStream();
        output.Write(new byte[] { 1, 2, 3 }, 0, 2);
        output.Write(new byte[] { 3, 4 });
        output.Flush();

        var result = output.Finish();
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, result.ToArray());
        Assert.Throws<ObjectDisposedException>(() => output.Write(new byte[] { 5 }, 0, 1));
        output.Dispose();
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, result.ToArray());
        result.Dispose();
    }

    [Fact]
    public void BufferOutputStreamDoesNotDisposeCallerSuppliedBuffer()
    {
        var buffer = new ResizableBuffer(8);
        var output = new BufferOutputStream(buffer);
        output.Write(new byte[] { 8, 9 }, 0, 2);
        output.Dispose();

        Assert.Equal(new byte[] { 8, 9 }, buffer.ToArray());
        buffer.Dispose();
    }

    [Fact]
    public void BufferReaderReadsAtOffsetsAndDoesNotDisposeBuffer()
    {
        var buffer = new ResizableBuffer(0);
        using (var output = new BufferOutputStream(buffer))
        {
            output.Write(new byte[] { 10, 20, 30, 40 }, 0, 4);
        }

        using (var reader = new BufferReader(buffer))
        {
            Assert.Equal(4, reader.Length);
            var destination = new byte[3];
            Assert.Equal(3, reader.ReadAt(1, destination));
            Assert.Equal(new byte[] { 20, 30, 40 }, destination);
            Assert.Equal(0, reader.ReadAt(4, destination));
            Assert.Throws<ArgumentOutOfRangeException>(() => reader.ReadAt(-1, destination));
        }

        Assert.Equal(new byte[] { 10, 20, 30, 40 }, buffer.ToArray());
        buffer.Dispose();
    }

    [Fact]
    public void DisposalInvalidatesBufferAccessAndReaderOperations()
    {
        var buffer = new ResizableBuffer(1);
        buffer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => buffer.ToArray());
        Assert.Throws<ObjectDisposedException>(() => _ = buffer.Capacity);
        Assert.Throws<ObjectDisposedException>(() => buffer.Resize(2));

        var readerBuffer = new ResizableBuffer(1);
        var reader = new BufferReader(readerBuffer);
        reader.Dispose();
        Assert.Throws<ObjectDisposedException>(() => reader.ReadAt(0, new byte[1]));
        Assert.Equal(new byte[] { 0 }, readerBuffer.ToArray());
        readerBuffer.Dispose();
    }

    [Fact]
    public void BufferOutputStreamAndBufferReaderRoundTripParquetFiles()
    {
        using var outputStream = new BufferOutputStream();
        using (var writer = new ParquetFileWriter(
                   outputStream,
                   new Column[] { new Column<int>("id"), new Column<string>("name") }))
        {
            using var rowGroup = writer.AppendRowGroup();
            using (var idWriter = rowGroup.NextColumn().LogicalWriter<int>())
                idWriter.WriteBatch(new[] { 10, 20, 30 });
            using (var nameWriter = rowGroup.NextColumn().LogicalWriter<string>())
                nameWriter.WriteBatch(new[] { "alpha", "beta", "gamma" });
            writer.Close();
        }

        using var buffer = outputStream.Finish();
        using var inputStream = new BufferReader(buffer);
        using var reader = new ParquetFileReader(inputStream);
        using var rowGroupReader = reader.RowGroup(0);
        using var idReader = rowGroupReader.Column(0).LogicalReader<int>();
        using var nameReader = rowGroupReader.Column(1).LogicalReader<string>();
        Assert.Equal(new[] { 10, 20, 30 }, idReader.ReadAll(3));
        Assert.Equal(new[] { "alpha", "beta", "gamma" }, nameReader.ReadAll(3));
    }
}
