using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ParquetSharpRust.IO;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestNativeCancellation
{
    [Fact]
    public void CancelingDuringPageReadStopsTheScanAndAllowsRetry()
    {
        using var data = new MemoryStream();
        var values = WriteMultiPageFile(data);

        using var source = new ReadCallbackFile(data);
        using var reader = new ParquetFileReader(source);
        using var rowGroup = reader.RowGroup(0);
        using var cancellation = new CancellationTokenSource();
        source.AfterRead = cancellation.Cancel;
        var bytesBefore = source.BytesRead;
        var error = Assert.Throws<OperationCanceledException>(() => rowGroup.Column(0, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.InRange(source.BytesRead - bytesBefore, 1, 8 * 1024);

        source.AfterRead = null;
        using var retry = rowGroup.Column(0, CancellationToken.None).LogicalReader<int>();
        Assert.Equal(values, retry.ReadAll(values.Length));
    }

    [Fact]
    public async Task CancelingDuringArrowDecodeDoesNotConsumeTheBatch()
    {
        using var data = new MemoryStream();
        var values = WriteMultiPageFile(data);
        using var source = new ReadCallbackFile(data);
        using var reader = new Arrow.FileReader(source);
        using var batches = reader.GetRecordBatchReader();
        using var cancellation = new CancellationTokenSource();
        source.AfterRead = cancellation.Cancel;
        var bytesBefore = source.BytesRead;
        var error = await Assert.ThrowsAsync<OperationCanceledException>(
            async () => await batches.ReadNextRecordBatchAsync(cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.InRange(source.BytesRead - bytesBefore, 1, 8 * 1024);

        source.AfterRead = null;
        using var retry = await batches.ReadNextRecordBatchAsync();
        var column = Assert.IsType<Apache.Arrow.Int32Array>(retry.Column(0));
        Assert.True(retry.Length > 0);
        Assert.Equal(values[0], column.GetValue(0));
        Assert.Equal(values[retry.Length - 1], column.GetValue(retry.Length - 1));
    }

    [Fact]
    public void CancelingDuringInspectorOpenReturnsNoReportAndLeavesStreamOpen()
    {
        using var data = new ReadCallbackStream();
        var values = WriteMultiPageFile(data);
        using var cancellation = new CancellationTokenSource();
        data.AfterRead = cancellation.Cancel;
        var error = Assert.Throws<OperationCanceledException>(() =>
        {
            ParquetInspector.Inspect(data, options: null, leaveOpen: true, cancellation.Token);
        });
        Assert.Equal(cancellation.Token, error.CancellationToken);

        data.AfterRead = null;
        Assert.Equal(values.Length, ParquetInspector.Inspect(data).NumRows);
    }

    [Fact]
    public void CancelingAfterOutputStartsFaultsWriterWithoutFinalizingPartialFile()
    {
        using var output = new WriteCallbackStream();
        using var properties = new WriterPropertiesBuilder()
            .Compression(Compression.Uncompressed).DisableDictionary().Build();
        var values = new int[100_000];
        var writer = new ParquetFileWriter(output,
            new Column[] { new Column<int>("first"), new Column<int>("second") }, null, properties, leaveOpen: true);
        using (writer)
        using (var group = writer.AppendBufferedRowGroup())
        using (var first = group.Column(0).LogicalWriter<int>())
        using (var second = group.Column(1).LogicalWriter<int>())
        using (var cancellation = new CancellationTokenSource())
        {
            using var alreadyCanceled = new CancellationTokenSource();
            alreadyCanceled.Cancel();
            var beforeWrite = Assert.Throws<OperationCanceledException>(() => first.WriteBatch(values, alreadyCanceled.Token));
            Assert.Equal(alreadyCanceled.Token, beforeWrite.CancellationToken);

            first.WriteBatch(values);
            second.WriteBatch(values);
            output.AfterWrite = cancellation.Cancel;
            var inFlight = Assert.Throws<OperationCanceledException>(() => group.Close(cancellation.Token));
            Assert.Equal(cancellation.Token, inFlight.CancellationToken);
            Assert.InRange(output.Length, 1, values.Length * sizeof(int) + 1024);
            Assert.Throws<InvalidOperationException>(() => writer.Close());

            output.AfterWrite = null;
            var lengthAtCancellation = output.Length;
            writer.Dispose();
            Assert.Equal(lengthAtCancellation, output.Length);
        }
    }

    [Fact]
    public void NonCancelableLogicalWritesHaveNoManagedAllocationAfterWarmup()
    {
        using var output = new MemoryStream();
        using var writer = new ParquetFileWriter(output, new Column[] { new Column<int>("value") }, leaveOpen: true);
        using var group = writer.AppendRowGroup();
        using var column = group.NextColumn().LogicalWriter<int>();
        var values = new int[256];
        for (var i = 0; i < 16; ++i) column.WriteBatch(values, CancellationToken.None);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 16; ++i) column.WriteBatch(values, CancellationToken.None);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArrowRowGroupTransitionsCanCancelThePreviousGroupFlush(bool buffered)
    {
        using var output = new WriteCallbackStream();
        using var properties = new WriterPropertiesBuilder()
            .Compression(Compression.Uncompressed).DisableDictionary().Build();
        var schema = new Apache.Arrow.Schema.Builder()
            .Field(field => field.Name("first").DataType(Apache.Arrow.Types.Int32Type.Default).Nullable(false))
            .Field(field => field.Name("second").DataType(Apache.Arrow.Types.Int32Type.Default).Nullable(false))
            .Build();
        using var values = new Apache.Arrow.Int32Array.Builder().AppendRange(new int[100_000]).Build();
        using var writer = new Arrow.FileWriter(output, schema, properties, leaveOpen: true);
        using var cancellation = new CancellationTokenSource();
        using var alreadyCanceled = new CancellationTokenSource();
        alreadyCanceled.Cancel();

        void StartGroup(CancellationToken token)
        {
            if (buffered) writer.NewBufferedRowGroup(token);
            else writer.NewRowGroup(values.Length, token);
        }

        StartGroup(CancellationToken.None);
        Assert.Equal(alreadyCanceled.Token,
            Assert.Throws<OperationCanceledException>(() => StartGroup(alreadyCanceled.Token)).CancellationToken);
        if (buffered)
        {
            using var batch = new Apache.Arrow.RecordBatch(schema, new[] { values, values }, values.Length);
            writer.WriteBufferedRecordBatch(batch);
        }
        else
        {
            writer.WriteColumnChunk(values);
            writer.WriteColumnChunk(values);
        }

        output.AfterWrite = cancellation.Cancel;
        Assert.Equal(cancellation.Token,
            Assert.Throws<OperationCanceledException>(() => StartGroup(cancellation.Token)).CancellationToken);
        Assert.Throws<InvalidOperationException>(() => writer.Close());

        output.AfterWrite = null;
        var lengthAtCancellation = output.Length;
        writer.Dispose();
        Assert.Equal(lengthAtCancellation, output.Length);
    }

    private static int[] WriteMultiPageFile(Stream data)
    {
        using var properties = new WriterPropertiesBuilder()
            .Compression(Compression.Uncompressed).DisableDictionary().DataPagesize(1024).WriteBatchSize(256).Build();
        var values = new int[32_768];
        for (var i = 0; i < values.Length; ++i) values[i] = i;
        using var writer = new ParquetFileWriter(data, new Column[] { new Column<int>("value") }, null, properties, leaveOpen: true);
        using var group = writer.AppendRowGroup();
        using var column = group.NextColumn().LogicalWriter<int>();
        column.WriteBatch(values);
        writer.Close();
        return values;
    }

    private sealed class ReadCallbackFile(Stream stream) : RandomAccessFile(stream, leaveOpen: true)
    {
        internal Action? AfterRead { get; set; }
        internal long BytesRead { get; private set; }

        public override int ReadAt(long position, Span<byte> destination)
        {
            var read = base.ReadAt(position, destination);
            BytesRead += read;
            AfterRead?.Invoke();
            return read;
        }
    }

    private sealed class WriteCallbackStream : MemoryStream
    {
        internal Action? AfterWrite { get; set; }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            base.Write(buffer);
            AfterWrite?.Invoke();
        }
    }

    private sealed class ReadCallbackStream : MemoryStream
    {
        internal Action? AfterRead { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, count);
            AfterRead?.Invoke();
            return read;
        }
    }
}
