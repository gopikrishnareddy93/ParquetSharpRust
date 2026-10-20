using System;
using System.Collections.Generic;
using System.IO;
using ParquetSharpRust.Schema;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestWriterInspection
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReferenceCountersAreCurrentColumnPageMetricsNotFinalStreamLength(bool dictionary)
    {
        using var stream = new MemoryStream();
        using var output = new ParquetSharp.IO.ManagedOutputStream(stream, leaveOpen: true);
        using var builder = new ParquetSharp.WriterPropertiesBuilder()
            .DataPageVersion(ParquetSharp.ParquetDataPageVersion.V2).DataPagesize(64).WriteBatchSize(16);
        if (dictionary) builder.EnableDictionary();
        else builder.DisableDictionary();
        using var properties = builder.Build();
        using var writer = new ParquetSharp.ParquetFileWriter(output,
            new ParquetSharp.Column[] { new ParquetSharp.Column<int>("first"), new ParquetSharp.Column<int>("second") },
            null, properties);
        using var group = writer.AppendRowGroup();
        Assert.Equal(0, group.TotalBytesWritten);
        Assert.Equal(0, group.TotalCompressedBytes);
        var values = new int[256];
        for (var index = 0; index < values.Length; ++index) values[index] = index % 4;
        var first = group.NextColumn();
        first.LogicalWriter<int>().WriteBatch(values);
        if (dictionary)
        {
            Assert.Equal(0, group.TotalBytesWritten);
            Assert.True(group.TotalCompressedBytes > 0);
        }
        else
        {
            Assert.True(group.TotalBytesWritten > 0);
            Assert.Equal(0, group.TotalCompressedBytes);
        }
        var firstBytes = first.Close();
        Assert.Equal(firstBytes, group.TotalBytesWritten);
        Assert.Equal(0, group.TotalCompressedBytes);
        var second = group.NextColumn();
        Assert.Equal(0, group.TotalBytesWritten);
        Assert.Equal(0, group.TotalCompressedBytes);
        second.LogicalWriter<int>().WriteBatch(values);
        var secondBytes = second.Close();
        Assert.Equal(secondBytes, group.TotalBytesWritten);
        group.Close();
        Assert.Equal(firstBytes + secondBytes, group.TotalBytesWritten);
        Assert.Equal(0, group.TotalCompressedBytes);
        writer.Close();
    }

    [Fact]
    public void ReferenceMetadataIsNullUntilCloseAndIsInvalidatedByWriterDisposal()
    {
        using var stream = new MemoryStream();
        using var output = new ParquetSharp.IO.ManagedOutputStream(stream, leaveOpen: true);
        var writer = new ParquetSharp.ParquetFileWriter(output,
            new ParquetSharp.Column[] { new ParquetSharp.Column<int>("id") });
        try
        {
            Assert.Null(writer.FileMetaData);
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 7, 11 });
            Assert.Null(writer.FileMetaData);
            group.Close();
            Assert.Null(writer.FileMetaData);
            writer.Close();
            using var metadata = writer.FileMetaData;
            Assert.NotNull(metadata);
            Assert.Equal(0, metadata.Size);
            Assert.Equal(2, metadata.NumRows);
            Assert.Equal("id", metadata.Schema.Column(0).Name);
            writer.Dispose();
            Assert.Throws<NullReferenceException>(() => metadata.NumRows);
        }
        finally
        {
            writer.Dispose();
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void NativeMetadataSnapshotWorksWithoutReadingOrSeekingOutput(bool encrypted, bool plaintextFooter)
    {
        var key = new byte[16];
        Array.Fill(key, (byte)42);
        using var encryptionBuilder = new FileEncryptionPropertiesBuilder(key);
        if (plaintextFooter) encryptionBuilder.SetPlaintextFooter();
        using var encryption = encrypted ? encryptionBuilder.Build() : null;
        using var propertiesBuilder = new WriterPropertiesBuilder().CreatedBy("inspection-test")
            .Compression(Compression.Zstd).EnableWritePageIndex();
        if (encryption != null) propertiesBuilder.Encryption(encryption);
        using var properties = propertiesBuilder.Build();
        var values = new Dictionary<string, string> { ["source"] = "before" };
        using var output = new WriteOnlyStream();
        var writer = new ParquetFileWriter(output, new Column[] { new Column<int>("id"), new Column<string>("label") },
            null, properties, values, leaveOpen: true);
        try
        {
            Assert.Null(writer.FileMetaData);
            for (var index = 0; index < 2; ++index)
            {
                using var group = writer.AppendRowGroup();
                group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { index, index + 1 });
                group.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "one", "two" });
                group.Close();
                Assert.Null(writer.FileMetaData);
            }
            values["source"] = "after";
            writer.Close();
            writer.Close();
            using var snapshot = writer.FileMetaData;
            using var another = writer.FileMetaData;
            Assert.NotNull(snapshot);
            Assert.NotNull(another);
            Assert.NotSame(snapshot, another);
            Assert.True(snapshot.Equals(another));
            Assert.Equal(0, snapshot.Size);
            Assert.Equal("inspection-test", snapshot.CreatedBy);
            Assert.Equal("after", snapshot.KeyValueMetadata["source"]);
            Assert.Equal(2, snapshot.NumColumns);
            Assert.Equal(2, snapshot.NumRowGroups);
            Assert.Equal(4, snapshot.NumRows);
            Assert.Equal(3, snapshot.NumSchemaElements);
            writer.Dispose();
            Assert.Throws<ObjectDisposedException>(() => writer.FileMetaData);
            Assert.Equal("label", snapshot.Schema.Column(1).Name);
            Assert.Equal(4, snapshot.NumRows);
            using var decryption = encrypted ? new FileDecryptionPropertiesBuilder().FooterKey(key).Build() : null;
            using var readerProperties = new ReaderProperties { FileDecryptionProperties = decryption };
            using var reader = new ParquetFileReader(new MemoryStream(output.Bytes), readerProperties);
            using var readMetadata = reader.FileMetaData;
            Assert.True(snapshot.Equals(readMetadata));
            using var groupReader = reader.RowGroup(1);
            Assert.Equal(new[] { 1, 2 }, groupReader.Column(0).LogicalReader<int>().ReadAll(2));
        }
        finally
        {
            writer.Dispose();
        }
    }

    [Fact]
    public void PathSnapshotCapturesSchemaAndEmptyFileWithoutReopeningOutput()
    {
        var path = Path.GetTempFileName();
        try
        {
            using var id = new PrimitiveNode("id", Repetition.Optional, LogicalType.None(), PhysicalType.Int64, fieldId: 17);
            using var nested = new GroupNode("nested", Repetition.Required, new Node[] { id });
            using var schema = new GroupNode("root", Repetition.Required, new Node[] { nested });
            using var properties = new WriterPropertiesBuilder().Build();
            using var writer = new ParquetFileWriter(path, schema, properties);
            Assert.Null(writer.FileMetaData);
            writer.Close();
            using var snapshot = writer.FileMetaData;
            Assert.NotNull(snapshot);
            Assert.Equal(0, snapshot.NumRows);
            Assert.Equal(0, snapshot.NumRowGroups);
            Assert.Equal(3, snapshot.NumSchemaElements);
            Assert.Equal("root", snapshot.Schema.Name);
            using var columnPath = snapshot.Schema.Column(0).Path;
            Assert.Equal("nested.id", columnPath.ToDotString());
            Assert.Equal(1, snapshot.Schema.Column(0).MaxDefinitionLevel);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedFinalizationDoesNotPublishSnapshotOrRetryOnDispose(bool flushFailure)
    {
        using var output = new WriteOnlyStream();
        var writer = new ParquetFileWriter(output, new Column[] { new Column<int>("id") }, leaveOpen: true);
        var group = writer.AppendRowGroup();
        group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 7, 11 });
        group.Close();
        output.FailWrite = !flushFailure;
        output.FailFlush = flushFailure;
        Assert.Throws<IOException>(() => writer.Close());
        Assert.Throws<InvalidOperationException>(() => writer.FileMetaData);
        var writes = output.WriteCalls;
        writer.Dispose();
        Assert.Equal(writes, output.WriteCalls);
        Assert.Throws<ObjectDisposedException>(() => writer.FileMetaData);
    }

    [Fact]
    public void DisposeFinalizesAndRespectsOutputOwnership()
    {
        using var output = new WriteOnlyStream();
        var writer = new ParquetFileWriter(output, new Column[] { new Column<int>("id") });
        writer.AppendRowGroup().NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 2, 3 });
        writer.Dispose();
        Assert.True(output.Disposed);
        Assert.Throws<ObjectDisposedException>(() => writer.FileMetaData);
        using var reader = new ParquetFileReader(new MemoryStream(output.Bytes));
        Assert.Equal(3, reader.FileMetaData.NumRows);
    }

    [Fact]
    public void DisabledChecksumPolicyIsSupportedAndEnableFailsExplicitly()
    {
        using var builder = new WriterPropertiesBuilder();
        Assert.Same(builder, builder.DisablePageChecksum());
        using var properties = builder.Build();
        Assert.False(properties.PageChecksumEnabled);
        Assert.Throws<NotSupportedException>(() => builder.EnablePageChecksum());
        Assert.False(builder.Build().PageChecksumEnabled);
        using var reference = new ParquetSharp.WriterPropertiesBuilder().DisablePageChecksum().Build();
        Assert.Equal(reference.PageChecksumEnabled, properties.PageChecksumEnabled);
    }

    private sealed class WriteOnlyStream : Stream
    {
        public byte[] Bytes => _inner.ToArray();
        public bool FailWrite { get; set; }
        public bool FailFlush { get; set; }
        public bool Disposed { get; private set; }
        public int WriteCalls { get; private set; }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !Disposed;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Flush()
        {
            if (FailFlush) throw new IOException("Injected flush failure.");
        }
        public override void Write(byte[] buffer, int offset, int count)
        {
            ++WriteCalls;
            if (FailWrite) throw new IOException("Injected write failure.");
            _inner.Write(buffer, offset, count);
        }
        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
        private readonly MemoryStream _inner = new();
    }
}
