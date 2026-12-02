using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using ParquetSharpRust;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestParquetFileWriter
{
    [Theory]
    [InlineData(Compression.Uncompressed)]
    [InlineData(Compression.Snappy)]
    [InlineData(Compression.Gzip)]
    [InlineData(Compression.Brotli)]
    [InlineData(Compression.Zstd)]
    [InlineData(Compression.Lz4)]
    [InlineData(Compression.Lz4Frame)]
    public void ParquetSharpReadsRepeatedBatchesAndRowGroups(Compression compression)
    {
        var path = Path.GetTempFileName();
        try
        {
            var metadata = new Dictionary<string, string> { ["source"] = "before" };
            var columns = new Column[] { new Column<int>("id", fieldId: 42), new Column<int?>("optional value") };
            using (var writer = new ParquetFileWriter(path, columns, compression, metadata))
            {
                for (var index = 0; index < 2; ++index)
                {
                    using var group = writer.AppendRowGroup();
                    using var first = group.NextColumn().LogicalWriter<int>();
                    first.WriteBatch(new[] { 99, int.MinValue, 0 }, 1, 2);
                    first.WriteBatch(new ReadOnlySpan<int>(new[] { int.MaxValue }));
                    using var second = group.NextColumn().LogicalWriter<int?>(bufferLength: 2);
                    second.WriteBatch(new int?[] { 7, null, 9 });
                }
                metadata["source"] = "after";
                writer.Close();
                writer.Close();
            }
            using var reader = new ParquetSharp.ParquetFileReader(path);
            Assert.Equal(6, reader.FileMetaData.NumRows);
            Assert.Equal(2, reader.FileMetaData.NumRowGroups);
            Assert.Equal("after", reader.FileMetaData.KeyValueMetadata["source"]);
            for (var index = 0; index < 2; ++index)
            {
                using var group = reader.RowGroup(index);
                using var first = group.Column(0).LogicalReader<int>();
                using var second = group.Column(1).LogicalReader<int?>();
                Assert.Equal(new[] { int.MinValue, 0, int.MaxValue }, first.ReadAll(3));
                Assert.Equal(new int?[] { 7, null, 9 }, second.ReadAll(3));
            }
            using var ourReader = new ParquetFileReader(path);
            var expectedCompression = compression == Compression.Lz4Frame ? Compression.Lz4 : compression;
            for (var index = 0; index < 2; ++index)
            {
                using var group = ourReader.RowGroup(index);
                using var chunkMetadata = group.MetaData.GetColumnChunkMetaData(0);
                Assert.Equal(expectedCompression, chunkMetadata.Compression);
                using var first = group.Column(0).LogicalReader<int>();
                using var second = group.Column(1).LogicalReader<int?>();
                Assert.Equal(new[] { int.MinValue, 0, int.MaxValue }, first.ReadAll(3));
                Assert.Equal(new int?[] { 7, null, 9 }, second.ReadAll(3));
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TypedColumnWriterDispatchesAndWritesDefinitionLevels()
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var writer = new ParquetFileWriter(path, new Column[]
            {
                new Column<int>("required"),
                new Column<int?>("optional"),
                new Column<int?>("spaced")
            }))
            {
                using var group = writer.AppendRowGroup();
                using (var required = group.NextColumn().Apply(new Int32ColumnWriterVisitor()))
                {
                    Assert.IsAssignableFrom<ColumnWriter>(required);
                    Assert.Equal(typeof(int), required.ElementType);
                    required.WriteBatch(new ReadOnlySpan<int>(new[] { 4, 5, 6 }));
                    Assert.Equal(3, required.RowWritten);
                }
                using (var optional = group.NextColumn().Apply(new Int32ColumnWriterVisitor()))
                {
                    optional.WriteBatch(3, new short[] { 1, 0, 1 }, default, new[] { 7, 9 });
                }
                using (var spaced = group.NextColumn().Apply(new Int32ColumnWriterVisitor()))
                {
                    spaced.WriteBatchSpaced(3, default, default, new byte[] { 5 }, 0, new[] { 11, 0, 13 });
                }
                writer.Close();
            }

            using var reader = new ParquetSharp.ParquetFileReader(path);
            using var rowGroup = reader.RowGroup(0);
            using var requiredReader = rowGroup.Column(0).LogicalReader<int>();
            using var optionalReader = rowGroup.Column(1).LogicalReader<int?>();
            using var spacedReader = rowGroup.Column(2).LogicalReader<int?>();
            Assert.Equal(new[] { 4, 5, 6 }, requiredReader.ReadAll(3));
            Assert.Equal(new int?[] { 7, null, 9 }, optionalReader.ReadAll(3));
            Assert.Equal(new int?[] { 11, null, 13 }, spacedReader.ReadAll(3));
            using var referenceReader = new ParquetSharp.ParquetFileReader(path);
            using var referenceGroup = referenceReader.RowGroup(0);
            using var referenceRequired = referenceGroup.Column(0).LogicalReader<int>();
            using var referenceOptional = referenceGroup.Column(1).LogicalReader<int?>();
            using var referenceSpaced = referenceGroup.Column(2).LogicalReader<int?>();
            Assert.Equal(new[] { 4, 5, 6 }, referenceRequired.ReadAll(3));
            Assert.Equal(new int?[] { 7, null, 9 }, referenceOptional.ReadAll(3));
            Assert.Equal(new int?[] { 11, null, 13 }, referenceSpaced.ReadAll(3));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void NonSeekableStreamAndAllNullColumnAreSupported()
    {
        using var output = new CaptureStream();
        using (var writer = new ParquetFileWriter(output, new Column[] { new Column<int?>("value") }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            using var column = group.NextColumn().LogicalWriter<int?>(1);
            column.WriteBatch(new ReadOnlySpan<int?>(new int?[] { null, null, null }));
            writer.Close();
        }
        Assert.False(output.Disposed);
        AssertFile(output.Bytes, new int?[] { null, null, null });
    }

    [Fact]
    public void ParquetSharpReadsColumnsSpanningMultiplePages()
    {
        var values = new int[300000];
        for (var index = 0; index < values.Length; ++index)
        {
            values[index] = unchecked((int)((uint)index * 2654435761u));
        }
        var path = Path.GetTempFileName();
        try
        {
            using (var writer = new ParquetFileWriter(path, new Column[] { new Column<int>("value") }))
            {
                using var group = writer.AppendRowGroup();
                using var column = group.NextColumn().LogicalWriter<int>();
                column.WriteBatch(values);
                column.WriteBatch(values);
                writer.Close();
            }
            using var reader = new ParquetSharp.ParquetFileReader(path);
            using var rowGroup = reader.RowGroup(0);
            using var logical = rowGroup.Column(0).LogicalReader<int>();
            Assert.Equal(values, logical.ReadAll(values.Length));
            Assert.Equal(values, logical.ReadAll(values.Length));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void EmptyBatchesAndEmptyRowGroupsAreValid()
    {
        using var output = new CaptureStream();
        using (var writer = new ParquetFileWriter(output, new Column[] { new Column<int?>("value") }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            using var column = group.NextColumn().LogicalWriter<int?>();
            column.WriteBatch(Array.Empty<int?>());
            writer.Close();
        }
        AssertFile(output.Bytes, Array.Empty<int?>());
    }

    [Fact]
    public void SchemaAndOptionsAreValidatedBeforeTruncatingPath()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "original");
            Assert.Throws<ArgumentException>(() => new ParquetFileWriter(path, new Column[] { new Column<int>("same"), new Column<int>("same") }));
            Assert.Throws<NotSupportedException>(() => new ParquetFileWriter(path, new Column[] { new Column<int>("value") }, (Compression)100));
            Assert.Equal("original", File.ReadAllText(path));
            Assert.Throws<NotSupportedException>(() => new Column<Uri>("unsupported"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void StaleChildrenAndTypeMismatchesAreRejectedWithoutFaultingWriter()
    {
        using var output = new MemoryStream();
        using var writer = new ParquetFileWriter(output, new Column[] { new Column<int>("first"), new Column<int>("second") });
        using var group = writer.AppendRowGroup();
        using var firstColumn = group.NextColumn();
        Assert.Throws<InvalidCastException>(() => firstColumn.LogicalWriter<long>());
        using var first = firstColumn.LogicalWriter<int>();
        first.WriteBatch(new[] { 1 });
        using var second = group.NextColumn().LogicalWriter<int>();
        Assert.Throws<InvalidOperationException>(() => first.WriteBatch(new[] { 2 }));
        Assert.Throws<InvalidOperationException>(() => group.NextColumn());
        second.WriteBatch(new[] { 3 });
        using var next = writer.AppendRowGroup();
        Assert.Throws<InvalidOperationException>(() => group.NextColumn());
        next.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 4 });
        next.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 5 });
        writer.Close();
    }

    [Fact]
    public void MissingColumnsAndUnequalRowCountsFailExplicitClose()
    {
        foreach (var missing in new[] { false, true })
        {
            using var output = new MemoryStream();
            using var writer = new ParquetFileWriter(output, new Column[] { new Column<int>("first"), new Column<int>("second") });
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 2 });
            if (!missing)
            {
                group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1 });
            }
            var error = Assert.Throws<InvalidOperationException>(() => writer.Close());
            Assert.Contains(missing ? "missing columns" : "row counts", error.Message);
            Assert.Throws<InvalidOperationException>(() => writer.AppendRowGroup());
        }
    }

    [Fact]
    public void OriginalStreamExceptionsAreRethrownAndWriterBecomesFaulted()
    {
        using var stream = new CaptureStream();
        using var writer = new ParquetFileWriter(stream, new Column[] { new Column<int>("value") });
        using var group = writer.AppendRowGroup();
        group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 2, 3 });
        var expected = new IOException("injected stream failure");
        stream.Failure = expected;
        Assert.Same(expected, Assert.Throws<IOException>(() => writer.Close()));
        Assert.Throws<InvalidOperationException>(() => writer.AppendRowGroup());
        writer.Dispose();
        Assert.True(stream.Disposed);
    }

    [Fact]
    public void ConstructorCallbackFailurePreservesExceptionAndLeavesCallerStreamOpen()
    {
        using var stream = new CaptureStream { Failure = new IOException("header write failed") };
        Assert.Same(stream.Failure, Assert.Throws<IOException>(() =>
            new ParquetFileWriter(stream, new Column[] { new Column<int>("value") })));
        Assert.False(stream.Disposed);
    }

    [Fact]
    public void DisposeCompletesValidFileAndChildDisposeDoesNotCloseColumn()
    {
        using var stream = new CaptureStream();
        var writer = new ParquetFileWriter(stream, new Column[] { new Column<int?>("value") });
        var group = writer.AppendRowGroup();
        var column = group.NextColumn();
        using (var logical = column.LogicalWriter<int?>()) logical.WriteBatch(new int?[] { 1 });
        column.LogicalWriter<int?>().WriteBatch(new int?[] { null });
        group.Dispose();
        column.Dispose();
        writer.Dispose();
        writer.Dispose();
        Assert.True(stream.Disposed);
        Assert.Throws<ObjectDisposedException>(() => writer.AppendRowGroup());
        AssertFile(stream.Bytes, new int?[] { 1, null });
    }

    [Fact]
    public void ReentrantCallbackFailsPredictablyInsteadOfDeadlocking()
    {
        using var stream = new CaptureStream();
        using var writer = new ParquetFileWriter(stream, new Column[] { new Column<int>("value") });
        using var group = writer.AppendRowGroup();
        group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1 });
        stream.OnWrite = () => writer.AppendRowGroup();
        var error = Assert.Throws<InvalidOperationException>(() => writer.Close());
        Assert.Contains("reentrant", error.Message);
    }

    [Fact]
    public void FlushFailureIsReportedByExplicitClose()
    {
        using var stream = new CaptureStream();
        using var writer = new ParquetFileWriter(stream, new Column[] { new Column<int>("value") });
        writer.AppendRowGroup().NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1 });
        var expected = new IOException("flush failed");
        stream.FlushFailure = expected;
        Assert.Same(expected, Assert.Throws<IOException>(() => writer.Close()));
        Assert.Throws<InvalidOperationException>(() => writer.Close());
    }

    [Fact]
    public void RowGroupClosePreservesDeferredStreamFailureForFileClose()
    {
        using var stream = new CaptureStream();
        using var writer = new ParquetFileWriter(stream, new Column[] { new Column<int>("value") });
        var group = writer.AppendRowGroup();
        group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 2, 3 });
        group.Close();
        var expected = new IOException("row-group stream failure");
        stream.Failure = expected;
        Assert.Same(expected, Assert.Throws<IOException>(() => writer.Close()));
        Assert.Throws<InvalidOperationException>(() => writer.AppendRowGroup());
    }

    [Fact]
    public void RowGroupCloseRejectsMissingColumnsAndFaultsWriter()
    {
        using var stream = new MemoryStream();
        using var writer = new ParquetFileWriter(
            stream, new Column[] { new Column<int>("first"), new Column<int>("second") });
        var group = writer.AppendRowGroup();
        group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 2 });
        var error = Assert.Throws<InvalidOperationException>(() => group.Close());
        Assert.Contains("missing columns", error.Message);
        Assert.Throws<InvalidOperationException>(() => writer.AppendRowGroup());
    }

    [Fact]
    public void PartialWriteFailureIsNotRetriedDuringCleanup()
    {
        using var stream = new CaptureStream();
        using var writer = new ParquetFileWriter(stream, new Column[] { new Column<int>("value") });
        writer.AppendRowGroup().NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 2, 3 });
        stream.Failure = new IOException("partial write failed");
        stream.PartialFailure = true;
        var headerLength = stream.Bytes.Length;
        Assert.Same(stream.Failure, Assert.Throws<IOException>(() => writer.Close()));
        Assert.True(stream.Bytes.Length > headerLength);
        var length = stream.Bytes.Length;
        writer.Dispose();
        Assert.Equal(length, stream.Bytes.Length);
    }

    [Fact]
    public void AbandonedWriterNeverInvokesStreamFromFinalizer()
    {
        using var stream = new CaptureStream();
        var reference = AbandonWriter(stream);
        var calls = stream.WriteCalls;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(reference.IsAlive);
        Assert.Equal(calls, stream.WriteCalls);
        Assert.False(stream.Disposed);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AbandonWriter(CaptureStream stream)
    {
        var writer = new ParquetFileWriter(stream, new Column[] { new Column<int>("value") });
        writer.AppendRowGroup().NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 2, 3 });
        writer.AppendRowGroup();
        return new WeakReference(writer);
    }

    [Fact]
    public async Task ConcurrentDisposeRacesWithActiveWriteAndMetricsCallsWithoutUseAfterFree()
    {
        var batch = new int[4096];
        for (var i = 0; i < batch.Length; ++i)
        {
            batch[i] = i;
        }

        // Part 1: Deterministic race where Dispose() runs on another thread while an FFI call is inside the managed stream callback.
        for (var iteration = 0; iteration < 16; ++iteration)
        {
            using var enteredCallback = new ManualResetEventSlim(false);
            using var allowCallbackReturn = new ManualResetEventSlim(false);
            using var stream = new CaptureStream();
            var writer = new ParquetFileWriter(stream, new Column[] { new Column<int>("value") });
            var group = writer.AppendRowGroup();
            using var col = group.NextColumn().LogicalWriter<int>();
            col.WriteBatch(batch);

            var trapArmed = 1;
            stream.OnWrite = () =>
            {
                if (Interlocked.Exchange(ref trapArmed, 0) == 1)
                {
                    enteredCallback.Set();
                    allowCallbackReturn.Wait(TimeSpan.FromSeconds(5));
                }
            };

            var flushTask = Task.Run(() => group.Close());
            Assert.True(enteredCallback.Wait(TimeSpan.FromSeconds(5)));

            // Call Dispose() from another thread while flushTask is actively inside the native FFI call.
            var disposeTask = Task.Run(() =>
            {
                writer.Dispose();
                allowCallbackReturn.Set();
            });

            await Task.WhenAll(flushTask, disposeTask);
            Assert.True(stream.Disposed);
            Assert.Throws<ObjectDisposedException>(() => writer.AppendRowGroup());
            Assert.Throws<ObjectDisposedException>(() => writer.GetMetricsSnapshot());
        }

        // Part 2: Multi-threaded stress race across dozens of iterations between AppendRowGroup/WriteBatch, GetMetricsSnapshot, and Dispose.
        for (var iteration = 0; iteration < 64; ++iteration)
        {
            using var stream = new CaptureStream();
            var writer = new ParquetFileWriter(
                stream,
                new Column[] { new Column<int>("id"), new Column<int>("value") },
                leaveOpen: true);
            using var startBarrier = new ManualResetEventSlim(false);

            var writeTask = Task.Run(() =>
            {
                startBarrier.Wait();
                for (var step = 0; step < 16; ++step)
                {
                    try
                    {
                        using var rowGroup = writer.AppendRowGroup();
                        using (var col0 = rowGroup.NextColumn().LogicalWriter<int>())
                        {
                            col0.WriteBatch(batch);
                        }
                        using (var col1 = rowGroup.NextColumn().LogicalWriter<int>())
                        {
                            col1.WriteBatch(batch);
                        }
                        rowGroup.Close();
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
                    {
                    }
                }
            });

            var metricsTask = Task.Run(() =>
            {
                startBarrier.Wait();
                for (var step = 0; step < 32; ++step)
                {
                    try
                    {
                        _ = writer.GetMetricsSnapshot();
                        _ = writer.InProgressRows;
                        _ = writer.EstimatedMemoryBytes;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
                    {
                    }
                }
            });

            var disposeTask = Task.Run(() =>
            {
                startBarrier.Wait();
                Thread.SpinWait((iteration % 8) * 200);
                writer.Dispose();
                writer.Dispose();
            });

            startBarrier.Set();
            await Task.WhenAll(writeTask, metricsTask, disposeTask);
            Assert.Throws<ObjectDisposedException>(() => writer.AppendRowGroup());
            Assert.Throws<ObjectDisposedException>(() => writer.GetMetricsSnapshot());
        }
    }

    [Fact]
    public void LargeRowGroupFlushDoesNotSplitOutputInto64KiBStreamWrites()
    {
        var values = new int[100_000];
        for (var i = 0; i < values.Length; ++i)
        {
            values[i] = i;
        }
        using var stream = new CaptureStream();
        using var props = new WriterPropertiesBuilder()
            .Compression(Compression.Uncompressed)
            .DisableDictionary()
            .DataPagesize(2 * 1024 * 1024)
            .Build();
        using var writer = new ParquetFileWriter(stream, new Column[] { new Column<int>("value") }, null, props, leaveOpen: true);
        using (var group = writer.AppendRowGroup())
        {
            using var col = group.NextColumn().LogicalWriter<int>();
            col.WriteBatch(values);
        }
        writer.Close();
        var metrics = writer.GetMetricsSnapshot();
        Assert.True(metrics.ManagedStreamBytesWritten >= 400_000);
        Assert.Equal(metrics.ManagedStreamCallbacks, stream.WriteCalls);
    }

    private static void AssertFile(byte[] bytes, int?[] expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, bytes);
            using var reader = new ParquetSharp.ParquetFileReader(path);
            using var group = reader.RowGroup(0);
            using var column = group.Column(0).LogicalReader<int?>();
            Assert.Equal(expected.Length, reader.FileMetaData.NumRows);
            Assert.Equal(expected, column.ReadAll(expected.Length));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class Int32ColumnWriterVisitor : IColumnWriterVisitor<ColumnWriter<int>>
    {
        public ColumnWriter<int> OnColumnWriter<TValue>(ColumnWriter<TValue> columnWriter) =>
            columnWriter as ColumnWriter<int>
            ?? throw new InvalidCastException($"Expected an Int32 column, got {typeof(TValue)}.");
    }

    private sealed class CaptureStream : Stream
    {
        internal IOException? Failure { get; set; }
        internal IOException? FlushFailure { get; set; }
        internal bool PartialFailure { get; set; }
        internal int WriteCalls { get; private set; }
        internal Action? OnWrite { get; set; }
        internal bool Disposed { get; private set; }
        internal byte[] Bytes => _bytes.ToArray();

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
            if (FlushFailure != null) throw FlushFailure;
        }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            ++WriteCalls;
            OnWrite?.Invoke();
            if (Failure != null)
            {
                if (PartialFailure) _bytes.Write(buffer.Slice(0, Math.Min(3, buffer.Length)));
                throw Failure;
            }
            _bytes.Write(buffer);
        }
        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            if (disposing) _bytes.Dispose();
            base.Dispose(disposing);
        }
        private readonly MemoryStream _bytes = new MemoryStream();
    }
}
