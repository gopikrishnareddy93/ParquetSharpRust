using System;
using System.IO;
using System.Threading.Tasks;
using ParquetSharpRust.Interop;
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

    [Fact]
    public void StandardBatchesBelowSixteenMegabytesRegisterZeroMemoryPressure()
    {
        const int rowCount = 100_000;
        var values = new double[rowCount];
        for (var i = 0; i < rowCount; ++i)
        {
            values[i] = i * 0.5;
        }

        using var stream = new MemoryStream();
        using var writer = new ParquetFileWriter(
            stream,
            new Column[] { new Column<double>("v0"), new Column<double>("v1") },
            compression: Compression.Snappy,
            leaveOpen: true);

        using (var rowGroup = writer.AppendRowGroup())
        {
            using (var col0 = rowGroup.NextColumn().LogicalWriter<double>())
                col0.WriteBatch(values);
            using (var col1 = rowGroup.NextColumn().LogicalWriter<double>())
                col1.WriteBatch(values);

            Assert.Equal(rowCount * sizeof(double) * 2L, writer.CurrentRowGroupMemoryPressureBytes);
            Assert.True(writer.CurrentRowGroupMemoryPressureBytes < NativeMemoryPressure.MinPressureThresholdBytes);
            Assert.Equal(0L, writer.RegisteredMemoryPressureBytes);
            Assert.Equal(0L, writer.Handle.RegisteredMemoryPressureBytes);
            rowGroup.Close();
        }

        Assert.Equal(0L, writer.CurrentRowGroupMemoryPressureBytes);
        Assert.Equal(0L, writer.RegisteredMemoryPressureBytes);
        writer.Close();
        Assert.Equal(0L, writer.RegisteredMemoryPressureBytes);
    }

    [Fact]
    public void LargeRowGroupsQuantizeRetainHighWatermarkAndReleaseMemoryPressureIdempotently()
    {
        const long step64MiB = 64L * 1024 * 1024;
        const long step128MiB = 128L * 1024 * 1024;

        var batch5MB = new long[625_000];
        var batch20MB = new long[2_500_000];
        using var properties = new WriterPropertiesBuilder()
            .Compression(Compression.Uncompressed)
            .MaxRowGroupLength(10_000_000)
            .Build();
        var columns = new Column[]
        {
            new Column<long>("c0"),
            new Column<long>("c1"),
            new Column<long>("c2"),
            new Column<long>("c3")
        };

        using var stream = new NullWriteStream();
        using var writer = new ParquetFileWriter(
            stream,
            columns,
            logicalTypeFactory: null,
            writerProperties: properties,
            leaveOpen: true);

        // Row group 1: 4 * 5 MB = 20 MB (~19.07 MiB >= 16 MiB floor) -> quantized to 64 MiB
        using (var rg1 = writer.AppendRowGroup())
        {
            for (var c = 0; c < columns.Length; ++c)
            {
                using var col = rg1.NextColumn().LogicalWriter<long>();
                col.WriteBatch(batch5MB);
            }

            Assert.Equal(20_000_000L, writer.CurrentRowGroupMemoryPressureBytes);
            Assert.Equal(step64MiB, writer.RegisteredMemoryPressureBytes);
            Assert.Equal(step64MiB, writer.Handle.RegisteredMemoryPressureBytes);
            rg1.Close();
        }

        // Closing row group resets current row group bytes, but retains high-watermark pressure
        Assert.Equal(0L, writer.CurrentRowGroupMemoryPressureBytes);
        Assert.Equal(step64MiB, writer.RegisteredMemoryPressureBytes);

        // Row group 2: 4 * 20 MB = 80 MB (> 64 MiB) -> quantized to 128 MiB
        using (var rg2 = writer.AppendRowGroup())
        {
            for (var c = 0; c < 3; ++c)
            {
                using var col = rg2.NextColumn().LogicalWriter<long>();
                col.WriteBatch(batch20MB);
            }

            Assert.Equal(60_000_000L, writer.CurrentRowGroupMemoryPressureBytes);
            Assert.Equal(step64MiB, writer.RegisteredMemoryPressureBytes);

            using (var col3 = rg2.NextColumn().LogicalWriter<long>())
            {
                col3.WriteBatch(batch20MB);
            }

            Assert.Equal(80_000_000L, writer.CurrentRowGroupMemoryPressureBytes);
            Assert.Equal(step128MiB, writer.RegisteredMemoryPressureBytes);
            rg2.Close();
        }

        // Row group 3: smaller row group (20 MB) retains 128 MiB watermark without churn
        using (var rg3 = writer.AppendRowGroup())
        {
            for (var c = 0; c < columns.Length; ++c)
            {
                using var col = rg3.NextColumn().LogicalWriter<long>();
                col.WriteBatch(batch5MB);
            }

            Assert.Equal(20_000_000L, writer.CurrentRowGroupMemoryPressureBytes);
            Assert.Equal(step128MiB, writer.RegisteredMemoryPressureBytes);
            rg3.Close();
        }

        writer.Close();
        Assert.Equal(0L, writer.RegisteredMemoryPressureBytes);
        Assert.Equal(0L, writer.Handle.RegisteredMemoryPressureBytes);

        // Sequential and concurrent ReleaseMemoryPressure / Dispose calls must be idempotent
        Parallel.Invoke(
            () => writer.Handle.ReleaseMemoryPressure(),
            () => writer.Handle.ReleaseMemoryPressure());
        writer.Dispose();
        writer.Dispose();
        Assert.Equal(0L, writer.RegisteredMemoryPressureBytes);
    }

    [Fact]
    public void DisposeWithoutExplicitCloseReleasesRegisteredMemoryPressure()
    {
        const long step64MiB = 64L * 1024 * 1024;
        var batch20MB = new long[2_500_000];
        using var properties = new WriterPropertiesBuilder()
            .Compression(Compression.Uncompressed)
            .MaxRowGroupLength(10_000_000)
            .Build();

        using var stream = new NullWriteStream();
        var writer = new ParquetFileWriter(
            stream,
            new Column[] { new Column<long>("v") },
            logicalTypeFactory: null,
            writerProperties: properties,
            leaveOpen: true);

        using (var rg = writer.AppendRowGroup())
        {
            using var col = rg.NextColumn().LogicalWriter<long>();
            col.WriteBatch(batch20MB);
            Assert.Equal(step64MiB, writer.RegisteredMemoryPressureBytes);
        }

        writer.Dispose();
        Assert.Equal(0L, writer.RegisteredMemoryPressureBytes);
        Assert.Equal(0L, writer.Handle.RegisteredMemoryPressureBytes);
    }

    private sealed class NullWriteStream : Stream
    {
        private long _length;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _length;
        public override long Position
        {
            get => _length;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            _length += count;
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _length += buffer.Length;
        }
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

