using System;
using System.IO;
using ParquetSharpRust.IO;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestIOAdapters
{
    [Fact]
    public void ManagedOutputStreamHonorsLeaveOpenAndDisposesIdempotently()
    {
        var stream = new MemoryStream();
        var output = new ManagedOutputStream(stream, leaveOpen: true);

        output.Stream.Write(new byte[] { 1, 2, 3 });
        output.Dispose();
        output.Dispose();

        Assert.True(stream.CanWrite);
        Assert.Equal(new byte[] { 1, 2, 3 }, stream.ToArray());
        stream.Dispose();
    }

    [Fact]
    public void ManagedOutputStreamDisposesOwnedStream()
    {
        var stream = new MemoryStream();
        var output = new ManagedOutputStream(stream);

        output.Dispose();

        Assert.False(stream.CanWrite);
    }

    [Fact]
    public void ManagedRandomAccessFileReadsAtPositionAndHonorsLeaveOpen()
    {
        var stream = new MemoryStream(new byte[] { 10, 20, 30, 40 });
        var file = new ManagedRandomAccessFile(stream, leaveOpen: true);
        Span<byte> destination = stackalloc byte[3];

        Assert.Equal(4, file.Length);
        Assert.Equal(3, file.ReadAt(1, destination));
        Assert.Equal(new byte[] { 20, 30, 40 }, destination.ToArray());
        Assert.Equal(0, file.ReadAt(4, destination));
        file.Dispose();
        file.Dispose();

        Assert.True(stream.CanRead);
        Assert.Throws<ObjectDisposedException>(() => _ = file.Length);
        stream.Dispose();
    }

    [Fact]
    public void ManagedRandomAccessFileDisposesOwnedStream()
    {
        var stream = new MemoryStream(new byte[] { 1 });
        var file = new ManagedRandomAccessFile(stream);

        file.Dispose();

        Assert.False(stream.CanRead);
    }
}
