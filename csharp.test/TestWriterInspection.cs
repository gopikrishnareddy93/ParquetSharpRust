using System;
using System.Collections.Generic;
using System.IO;
using ParquetSharpRust.Schema;
using Xunit;

namespace ParquetSharpRust.Test;

[Collection("Managed memory pool")]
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
            Assert.Equal(0, metadata.MetadataSize);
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
    public async System.Threading.Tasks.Task PageChecksumPolicyRoundTripsAndDetectsCorruptedPagesWhenVerificationEnabled()
    {
        using var builder = new WriterPropertiesBuilder();
        Assert.False(builder.Build().PageChecksumEnabled);
        Assert.Same(builder, builder.EnablePageChecksum());
        using var enabledProperties = builder.Build();
        Assert.True(enabledProperties.PageChecksumEnabled);
        Assert.Same(builder, builder.DisablePageChecksum());
        using var disabledProperties = builder.Build();
        Assert.False(disabledProperties.PageChecksumEnabled);

        using var referenceDisabled = new ParquetSharp.WriterPropertiesBuilder().DisablePageChecksum().Build();
        using var referenceEnabled = new ParquetSharp.WriterPropertiesBuilder().EnablePageChecksum().Build();
        Assert.Equal(referenceDisabled.PageChecksumEnabled, disabledProperties.PageChecksumEnabled);
        Assert.Equal(referenceEnabled.PageChecksumEnabled, enabledProperties.PageChecksumEnabled);

        var originalDefault = DefaultWriterProperties.PageChecksumEnabled;
        try
        {
            DefaultWriterProperties.PageChecksumEnabled = true;
            using var fromDefaultEnabled = new WriterPropertiesBuilder().Build();
            Assert.True(fromDefaultEnabled.PageChecksumEnabled);
            Assert.False(WriterProperties.GetDefaultWriterProperties().PageChecksumEnabled);

            DefaultWriterProperties.PageChecksumEnabled = false;
            using var fromDefaultDisabled = new WriterPropertiesBuilder().Build();
            Assert.False(fromDefaultDisabled.PageChecksumEnabled);
        }
        finally
        {
            DefaultWriterProperties.PageChecksumEnabled = originalDefault;
        }

        using var writerProperties = new WriterPropertiesBuilder()
            .Compression(Compression.Uncompressed)
            .DisableDictionary()
            .EnablePageChecksum()
            .Build();
        using var output = new MemoryStream();
        var expected = new[] { 101, 202, 303, 404 };
        using (var writer = new ParquetFileWriter(
                   output,
                   new Column[] { new Column<int>("id") },
                   null,
                   writerProperties,
                   leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(expected);
            writer.Close();
        }

        var validBytes = output.ToArray();

        using (var verifyProps = ReaderProperties.GetDefaultReaderProperties())
        {
            verifyProps.EnablePageChecksumVerification();
            Assert.True(verifyProps.PageChecksumVerification);
            using var reader = new ParquetFileReader(new MemoryStream(validBytes), verifyProps);
            using var rg = reader.RowGroup(0);
            Assert.Equal(expected, rg.Column(0).LogicalReader<int>().ReadAll(expected.Length));

            using var arrowProps = Arrow.ArrowReaderProperties.GetDefault();
            using var arrowReader = new Arrow.FileReader(new MemoryStream(validBytes), verifyProps, arrowProps);
            using var batchReader = arrowReader.GetRecordBatchReader();
            using var batch = await batchReader.ReadNextRecordBatchAsync();
            Assert.NotNull(batch);
            Assert.Equal(expected.Length, batch!.Length);
        }

        // Locate and corrupt the final i32 value in the data page payload.
        var corruptedBytes = (byte[])validBytes.Clone();
        var pattern = new byte[expected.Length * sizeof(int)];
        Buffer.BlockCopy(expected, 0, pattern, 0, pattern.Length);
        var payloadOffset = validBytes.AsSpan().IndexOf(pattern);
        Assert.True(payloadOffset >= 4, "Could not locate uncompressed page payload in Parquet output.");
        corruptedBytes[payloadOffset + pattern.Length - 1] ^= 0x01;

        // Without checksum verification, reading succeeds with the corrupted value.
        using (var unverifiedProps = ReaderProperties.GetDefaultReaderProperties())
        {
            unverifiedProps.DisablePageChecksumVerification();
            Assert.False(unverifiedProps.PageChecksumVerification);
            using var reader = new ParquetFileReader(new MemoryStream(corruptedBytes), unverifiedProps);
            using var rg = reader.RowGroup(0);
            var readValues = rg.Column(0).LogicalReader<int>().ReadAll(expected.Length);
            Assert.NotEqual(expected, readValues);
        }

        // With checksum verification enabled, reading throws ParquetException across column and Arrow readers.
        using (var verifyProps = ReaderProperties.GetDefaultReaderProperties())
        {
            verifyProps.EnablePageChecksumVerification();
            using var reader = new ParquetFileReader(new MemoryStream(corruptedBytes), verifyProps);
            using var rg = reader.RowGroup(0);
            var ex = Assert.Throws<ParquetException>(() => rg.Column(0).LogicalReader<int>().ReadAll(expected.Length));
            Assert.Contains("crc", ex.Message, StringComparison.OrdinalIgnoreCase);

            using var arrowProps = Arrow.ArrowReaderProperties.GetDefault();
            using var arrowReader = new Arrow.FileReader(new MemoryStream(corruptedBytes), verifyProps, arrowProps);
            using var batchReader = arrowReader.GetRecordBatchReader();
            var arrowEx = await Assert.ThrowsAsync<ParquetException>(async () => await batchReader.ReadNextRecordBatchAsync());
            Assert.Contains("crc", arrowEx.Message, StringComparison.OrdinalIgnoreCase);
        }

        // Also verify interop with reference ParquetSharp reader when PageChecksumVerification is enabled.
        using (var refVerifyProps = ParquetSharp.ReaderProperties.GetDefaultReaderProperties())
        {
            refVerifyProps.EnablePageChecksumVerification();
            using var refValidReader = new ParquetSharp.ParquetFileReader(new MemoryStream(validBytes), refVerifyProps);
            using var refValidRg = refValidReader.RowGroup(0);
            Assert.Equal(expected, refValidRg.Column(0).LogicalReader<int>().ReadAll(expected.Length));

            using var refCorruptReader = new ParquetSharp.ParquetFileReader(new MemoryStream(corruptedBytes), refVerifyProps);
            using var refCorruptRg = refCorruptReader.RowGroup(0);
            Assert.Throws<ParquetSharp.ParquetException>(() => refCorruptRg.Column(0).LogicalReader<int>().ReadAll(expected.Length));
        }
    }

    [Fact]
    public void RowGroupMetricsAndInt96RoundTripWorkAcrossSequentialAndBufferedGroups()
    {
        using var stream = new MemoryStream();
        using var schema = new GroupNode("schema", Repetition.Required, new Node[]
        {
            new PrimitiveNode("ts96", Repetition.Optional, LogicalType.None(), PhysicalType.Int96),
            new PrimitiveNode("id", Repetition.Required, LogicalType.None(), PhysicalType.Int32)
        });
        using var props = new WriterPropertiesBuilder().Compression(Compression.Uncompressed).Build();
        var v0 = new Int96(100, 200, 2440588);
        var v1 = new Int96(300, 400, 2440589);
        using (var writer = new ParquetFileWriter(stream, schema, props, leaveOpen: true))
        {
            using (var seqGroup = writer.AppendRowGroup())
            {
                Assert.False(seqGroup.Buffered);
                Assert.Throws<InvalidOperationException>(() => seqGroup.Column(1));
                Assert.Equal(0, seqGroup.TotalBytesWritten);
                Assert.Equal(0, seqGroup.TotalCompressedBytes);
                using var col0 = (ColumnWriter<Int96>)seqGroup.NextColumn();
                col0.WriteBatch(2, new short[] { 1, 0 }, null, new[] { v0 });
                var col0Bytes = col0.Close();
                Assert.True(col0Bytes > 0);
                using var col1 = (ColumnWriter<int>)seqGroup.NextColumn();
                col1.WriteBatch(new[] { 10, 20 });
                var col1Bytes = col1.Close();
                seqGroup.Close();
                Assert.Equal(col0Bytes + col1Bytes, seqGroup.TotalBytesWritten);
            }

            using (var bufGroup = writer.AppendBufferedRowGroup())
            {
                Assert.True(bufGroup.Buffered);
                Assert.Throws<ParquetException>(() => bufGroup.NextColumn());
                var col1 = (ColumnWriter<int>)bufGroup.Column(1);
                var col0 = (ColumnWriter<Int96>)bufGroup.Column(0);
                col1.WriteBatch(new[] { 30 });
                col0.WriteBatch(1, new short[] { 1 }, null, new[] { v1 });
                col1.WriteBatch(new[] { 40 });
                col0.WriteBatch(1, new short[] { 0 }, null, Array.Empty<Int96>());
                bufGroup.Close();
                Assert.True(bufGroup.TotalBytesWritten > 0);
            }

            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        Assert.Equal(2, reader.FileMetaData.NumRowGroups);
        using var rg0 = reader.RowGroup(0);
        using var r0Col0 = (ColumnReader<Int96>)rg0.Column(0);
        var def0 = new short[2];
        var val0 = new Int96[2];
        Assert.Equal(2, r0Col0.ReadBatch(2, def0, null, val0, out var read0));
        Assert.Equal(1, read0);
        Assert.Equal(new short[] { 1, 0 }, def0);
        Assert.Equal(v0, val0[0]);

        using var rg1 = reader.RowGroup(1);
        using var r1Col0 = (ColumnReader<Int96>)rg1.Column(0);
        var def1 = new short[2];
        var val1 = new Int96[2];
        Assert.Equal(2, r1Col0.ReadBatch(2, def1, null, val1, out var read1));
        Assert.Equal(1, read1);
        Assert.Equal(new short[] { 1, 0 }, def1);
        Assert.Equal(v1, val1[0]);
        using var r1Col1 = rg1.Column(1).LogicalReader<int>();
        Assert.Equal(new[] { 30, 40 }, r1Col1.ReadAll(2));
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
