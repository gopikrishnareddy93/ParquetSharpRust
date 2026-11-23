using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Apache.Arrow;
using Apache.Arrow.Types;
using ParquetSharpRust.Arrow;
using ParquetSharpRust.RowOriented;
using Xunit;
using ArrowField = Apache.Arrow.Field;
using ArrowSchema = Apache.Arrow.Schema;

namespace ParquetSharpRust.Test;

[CollectionDefinition("Telemetry", DisableParallelization = true)]
public sealed class TelemetryTestCollection
{
}

[Collection("Telemetry")]
public sealed class TestTelemetry
{
    [Fact]
    public void LiveWriterEstimatesIncreaseDuringWriteAndResetAfterFlush()
    {
        using var buffer = new MemoryStream();
        var columns = new Column[]
        {
            new Column<long>("id"),
            new Column<string>("payload"),
        };

        using var writer = new ParquetFileWriter(buffer, columns, compression: Compression.Snappy, leaveOpen: true);
        Assert.Equal(0, writer.InProgressRows);
        Assert.Equal(0, writer.EstimatedInProgressBytes);
        Assert.True(writer.EstimatedMemoryBytes >= 0);

        using var rowGroup = writer.AppendBufferedRowGroup();
        Assert.Equal(0, rowGroup.InProgressRows);
        Assert.Equal(0, rowGroup.EstimatedInProgressBytes);

        using var col0 = rowGroup.Column(0).LogicalWriter<long>();
        using var col1 = rowGroup.Column(1).LogicalWriter<string>();

        var idsBatch1 = Enumerable.Range(0, 250).Select(i => (long)i).ToArray();
        var payloadsBatch1 = Enumerable.Range(0, 250).Select(i => $"payload-row-{i:D6}-data").ToArray();
        col0.WriteBatch(idsBatch1);
        col1.WriteBatch(payloadsBatch1);

        var rowsAfterBatch1 = writer.InProgressRows;
        var inProgressAfterBatch1 = writer.EstimatedInProgressBytes;
        var memoryAfterBatch1 = writer.EstimatedMemoryBytes;

        Assert.Equal(250, rowsAfterBatch1);
        Assert.Equal(250, rowGroup.InProgressRows);
        Assert.True(inProgressAfterBatch1 > 0);
        Assert.Equal(inProgressAfterBatch1, rowGroup.EstimatedInProgressBytes);
        Assert.True(memoryAfterBatch1 >= inProgressAfterBatch1);
        Assert.Equal(memoryAfterBatch1, rowGroup.EstimatedMemoryBytes);

        var idsBatch2 = Enumerable.Range(250, 250).Select(i => (long)i).ToArray();
        var payloadsBatch2 = Enumerable.Range(250, 250).Select(i => $"payload-row-{i:D6}-data").ToArray();
        col0.WriteBatch(idsBatch2);
        col1.WriteBatch(payloadsBatch2);

        var rowsAfterBatch2 = writer.InProgressRows;
        var inProgressAfterBatch2 = writer.EstimatedInProgressBytes;
        var memoryAfterBatch2 = writer.EstimatedMemoryBytes;

        Assert.Equal(500, rowsAfterBatch2);
        Assert.Equal(500, rowGroup.InProgressRows);
        Assert.True(inProgressAfterBatch2 > inProgressAfterBatch1);
        Assert.True(memoryAfterBatch2 >= inProgressAfterBatch2);

        var inProgressSnap = writer.GetMetricsSnapshot();
        Assert.Equal(500, inProgressSnap.TotalRowsWritten);
        Assert.Equal(0, inProgressSnap.RowGroupsFlushed);
        Assert.True(inProgressSnap.PeakEstimatedNativeMemoryBytes >= memoryAfterBatch2);

        rowGroup.Close();

        Assert.Equal(0, writer.InProgressRows);
        Assert.Equal(0, writer.EstimatedInProgressBytes);
        Assert.Equal(0, rowGroup.InProgressRows);
        Assert.Equal(0, rowGroup.EstimatedInProgressBytes);

        writer.Close();

        var finalSnap = writer.GetMetricsSnapshot();
        Assert.Equal(500, finalSnap.TotalRowsWritten);
        Assert.Equal(1, finalSnap.RowGroupsFlushed);
        Assert.True(finalSnap.PeakEstimatedNativeMemoryBytes >= memoryAfterBatch2);
    }

    [Fact]
    public void ByteBudgetedRowGroupFlushingCreatesExpectedRowGroups()
    {
        using var buffer = new MemoryStream();
        var columns = new Column[]
        {
            new Column<int>("id"),
            new Column<string>("text"),
        };

        const long targetRowGroupBytes = 16 * 1024;
        const int batchRows = 100;
        const int totalBatches = 20;

        using (var writer = new ParquetFileWriter(buffer, columns, compression: Compression.Uncompressed, leaveOpen: true))
        {
            var rg = writer.AppendBufferedRowGroup();
            var col0 = rg.Column(0).LogicalWriter<int>();
            var col1 = rg.Column(1).LogicalWriter<string>();

            try
            {
                for (var batchIndex = 0; batchIndex < totalBatches; ++batchIndex)
                {
                    var ids = Enumerable.Range(batchIndex * batchRows, batchRows).ToArray();
                    var texts = ids.Select(i => $"record-{i:D6}-{new string('x', 40)}").ToArray();
                    col0.WriteBatch(ids);
                    col1.WriteBatch(texts);

                    if (writer.EstimatedInProgressBytes >= targetRowGroupBytes && batchIndex + 1 < totalBatches)
                    {
                        col0.Dispose();
                        col1.Dispose();
                        rg.Close();
                        rg.Dispose();

                        Assert.Equal(0, writer.InProgressRows);
                        Assert.Equal(0, writer.EstimatedInProgressBytes);

                        rg = writer.AppendBufferedRowGroup();
                        col0 = rg.Column(0).LogicalWriter<int>();
                        col1 = rg.Column(1).LogicalWriter<string>();
                    }
                }
            }
            finally
            {
                col0.Dispose();
                col1.Dispose();
                rg.Dispose();
            }

            writer.Close();
            var snap = writer.GetMetricsSnapshot();
            Assert.Equal(batchRows * totalBatches, snap.TotalRowsWritten);
            Assert.True(snap.RowGroupsFlushed >= 3, $"Expected >= 3 flushed row groups, got {snap.RowGroupsFlushed}");
        }

        using var reader = new ParquetFileReader(new MemoryStream(buffer.ToArray(), writable: false));
        using var meta = reader.FileMetaData;
        Assert.Equal(batchRows * totalBatches, meta.NumRows);
        Assert.True(meta.NumRowGroups >= 3);
    }

    [Fact]
    public void ArrowFileWriterExposesLiveEstimatesAndMetricsSnapshot()
    {
        using var buffer = new MemoryStream();
        var schema = new ArrowSchema.Builder()
            .Field(new ArrowField("id", Int64Type.Default, nullable: false))
            .Field(new ArrowField("name", StringType.Default, nullable: true))
            .Build();

        using var writer = new FileWriter(buffer, schema, leaveOpen: true);
        Assert.Equal(0, writer.InProgressRows);
        Assert.Equal(0, writer.EstimatedInProgressBytes);

        RecordBatch BuildBatch(int start, int count)
        {
            var idBuilder = new Int64Array.Builder();
            var nameBuilder = new StringArray.Builder();
            for (var i = 0; i < count; ++i)
            {
                idBuilder.Append(start + i);
                nameBuilder.Append($"arrow-user-{start + i:D5}");
            }
            return new RecordBatch(schema, new IArrowArray[] { idBuilder.Build(), nameBuilder.Build() }, count);
        }

        writer.NewBufferedRowGroup();

        using (var batch1 = BuildBatch(0, 120))
        {
            writer.WriteBufferedRecordBatch(batch1);
        }

        var inProgressAfterBatch1 = writer.EstimatedInProgressBytes;
        Assert.Equal(120, writer.InProgressRows);
        Assert.True(inProgressAfterBatch1 > 0);
        Assert.True(writer.EstimatedMemoryBytes >= inProgressAfterBatch1);

        using (var batch2 = BuildBatch(120, 80))
        {
            writer.WriteBufferedRecordBatch(batch2);
        }

        Assert.Equal(200, writer.InProgressRows);
        Assert.True(writer.EstimatedInProgressBytes > inProgressAfterBatch1);

        writer.NewBufferedRowGroup();
        Assert.Equal(0, writer.InProgressRows);
        Assert.Equal(0, writer.EstimatedInProgressBytes);

        using (var batch3 = BuildBatch(200, 50))
        {
            writer.WriteRecordBatch(batch3);
        }

        writer.Close();

        var snap = writer.GetMetricsSnapshot();
        Assert.Equal(250, snap.TotalRowsWritten);
        Assert.Equal(2, snap.RowGroupsFlushed);
        Assert.True(snap.TotalUncompressedBytes > 0);
        Assert.True(snap.TotalCompressedBytes > 0);
        Assert.True(snap.PeakEstimatedNativeMemoryBytes > 0);
        Assert.True(snap.FfiWriteCalls > 0);
        Assert.True(snap.ManagedStreamCallbacks > 0);
        Assert.Equal(buffer.Length, snap.ManagedStreamBytesWritten);
        Assert.True(snap.TotalFlushDuration > TimeSpan.Zero);
    }

    [Fact]
    public async Task WriterAndReaderMetricsSnapshotsAreAccurateAcrossApis()
    {
        using var stream = new MemoryStream();
        using (var outputStream = new IO.ManagedOutputStream(stream, leaveOpen: true))
        using (var rowWriter = ParquetFile.CreateRowWriter<(int Id, string Name, double Score)>(
                   outputStream,
                   columnNames: new[] { "Id", "Name", "Score" },
                   compression: Compression.Snappy))
        {
            var rows1 = Enumerable.Range(0, 150)
                .Select(i => (i, $"item-{i:D4}", i * 1.5))
                .ToArray();
            rowWriter.WriteRows(rows1);

            var liveSnap = rowWriter.GetMetricsSnapshot();
            Assert.Equal(150, rowWriter.InProgressRows);
            Assert.True(liveSnap.PeakEstimatedNativeMemoryBytes >= 0);

            rowWriter.StartNewRowGroup();
            var rows2 = Enumerable.Range(150, 100)
                .Select(i => (i, $"item-{i:D4}", i * 2.5))
                .ToArray();
            rowWriter.WriteRows(rows2);
            rowWriter.Close();

            var writerSnap = rowWriter.GetMetricsSnapshot();
            Assert.Equal(250, writerSnap.TotalRowsWritten);
            Assert.Equal(2, writerSnap.RowGroupsFlushed);
            Assert.True(writerSnap.TotalUncompressedBytes > 0);
            Assert.True(writerSnap.TotalCompressedBytes > 0);
            Assert.True(writerSnap.PeakEstimatedNativeMemoryBytes > 0);
            Assert.True(writerSnap.FfiWriteCalls >= 6);
            Assert.True(writerSnap.ManagedStreamCallbacks > 0);
            Assert.Equal(stream.Length, writerSnap.ManagedStreamBytesWritten);
            Assert.True(writerSnap.TotalFlushDuration > TimeSpan.Zero);
        }

        var parquetBytes = stream.ToArray();

        using (var fileReader = new ParquetFileReader(new MemoryStream(parquetBytes, writable: false)))
        {
            var initialReaderSnap = fileReader.GetMetricsSnapshot();
            Assert.Equal(0, initialReaderSnap.TotalRowsRead);
            Assert.Equal(0, initialReaderSnap.RowGroupsRead);
            Assert.Equal(0, initialReaderSnap.ColumnsRead);
            Assert.Equal(1, initialReaderSnap.FfiReadCalls); // metadata read
            Assert.Equal(parquetBytes.LongLength, initialReaderSnap.ManagedStreamBytesRead);
            Assert.True(initialReaderSnap.TotalReadDuration > TimeSpan.Zero);

            using (var rg0 = fileReader.RowGroup(0))
            {
                using var col0 = rg0.Column(0).LogicalReader<int>();
                using var col1 = rg0.Column(1).LogicalReader<string>();
                Assert.Equal(150, col0.ReadAll(150).Length);
                Assert.Equal(150, col1.ReadAll(150).Length);
            }

            var midSnap = fileReader.GetMetricsSnapshot();
            Assert.Equal(150, midSnap.TotalRowsRead);
            Assert.Equal(1, midSnap.RowGroupsRead);
            Assert.Equal(2, midSnap.ColumnsRead);
            Assert.True(midSnap.TotalUncompressedBytes > 0);
            Assert.True(midSnap.TotalCompressedBytes > 0);
            Assert.Equal(3, midSnap.FfiReadCalls);

            using (var rg1 = fileReader.RowGroup(1))
            {
                using var col0 = rg1.Column(0);
                Assert.Equal(40, col0.Skip(40));
                using var logical0 = col0.LogicalReader<int>();
                Assert.Equal(60, logical0.ReadAll(60).Length);
            }

            var finalReaderSnap = fileReader.GetMetricsSnapshot();
            Assert.Equal(250, finalReaderSnap.TotalRowsRead);
            Assert.Equal(2, finalReaderSnap.RowGroupsRead);
            Assert.Equal(3, finalReaderSnap.ColumnsRead);
            Assert.Equal(4, finalReaderSnap.FfiReadCalls);
            Assert.True(finalReaderSnap.TotalReadDuration >= midSnap.TotalReadDuration);
        }

        using (var inputStream = new MemoryStream(parquetBytes, writable: false))
        using (var randomAccess = new IO.ManagedRandomAccessFile(inputStream, leaveOpen: true))
        using (var rowReader = ParquetFile.CreateRowReader<(int Id, string Name, double Score)>(randomAccess))
        {
            var allRows = rowReader.ReadRows();
            Assert.Equal(250, allRows.Length);
            var rowReaderSnap = rowReader.GetMetricsSnapshot();
            Assert.Equal(250, rowReaderSnap.TotalRowsRead);
            Assert.Equal(2, rowReaderSnap.RowGroupsRead);
            Assert.Equal(6, rowReaderSnap.ColumnsRead);
        }

        using (var arrowReader = new FileReader(new MemoryStream(parquetBytes, writable: false)))
        {
            using var batchReader = arrowReader.GetRecordBatchReader();
            var totalArrowRows = 0;
            while (await batchReader.ReadNextRecordBatchAsync() is { } batch)
            {
                using (batch)
                {
                    totalArrowRows += batch.Length;
                }
            }
            Assert.Equal(250, totalArrowRows);
            var arrowSnap = arrowReader.GetMetricsSnapshot();
            Assert.Equal(250, arrowSnap.TotalRowsRead);
            Assert.Equal(2, arrowSnap.RowGroupsRead);
            Assert.Equal(6, arrowSnap.ColumnsRead);
        }
    }

    [Fact]
    public void SystemDiagnosticsMetricsInstrumentsEmitMeasurementsToMeterListener()
    {
        var counterTotals = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);
        var histogramMeasurements = new ConcurrentDictionary<string, List<double>>(StringComparer.Ordinal);
        var instrumentUnits = new ConcurrentDictionary<string, string?>(StringComparer.Ordinal);

        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Meter.Name == ParquetSharpRustTelemetry.MeterName)
                {
                    instrumentUnits[instrument.Name] = instrument.Unit;
                    meterListener.EnableMeasurementEvents(instrument);
                }
            }
        };

        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            counterTotals.AddOrUpdate(instrument.Name, measurement, (_, existing) => existing + measurement);
        });

        listener.SetMeasurementEventCallback<double>((instrument, measurement, _, _) =>
        {
            var list = histogramMeasurements.GetOrAdd(instrument.Name, _ => new List<double>());
            lock (list)
            {
                list.Add(measurement);
            }
        });

        listener.Start();

        using var stream = new MemoryStream();
        var columns = new Column[]
        {
            new Column<int>("id"),
            new Column<string>("label"),
        };

        using (var writer = new ParquetFileWriter(stream, columns, compression: Compression.Snappy, leaveOpen: true))
        {
            for (var rgIndex = 0; rgIndex < 2; ++rgIndex)
            {
                using var rg = writer.AppendRowGroup();
                using (var col0 = rg.NextColumn().LogicalWriter<int>())
                {
                    col0.WriteBatch(Enumerable.Range(rgIndex * 100, 100).ToArray());
                }
                using (var col1 = rg.NextColumn().LogicalWriter<string>())
                {
                    col1.WriteBatch(Enumerable.Range(rgIndex * 100, 100).Select(i => $"val-{i}").ToArray());
                }
            }
            writer.Close();
        }

        using (var reader = new ParquetFileReader(new MemoryStream(stream.ToArray(), writable: false)))
        {
            for (var rgIndex = 0; rgIndex < 2; ++rgIndex)
            {
                using var rg = reader.RowGroup(rgIndex);
                using var col0 = rg.Column(0).LogicalReader<int>();
                using var col1 = rg.Column(1).LogicalReader<string>();
                Assert.Equal(100, col0.ReadAll(100).Length);
                Assert.Equal(100, col1.ReadAll(100).Length);
            }
        }

        Assert.Equal("{row}", instrumentUnits["parquetsharprust.writer.rows"]);
        Assert.Equal("By", instrumentUnits["parquetsharprust.writer.bytes.compressed"]);
        Assert.Equal("By", instrumentUnits["parquetsharprust.writer.bytes.uncompressed"]);
        Assert.Equal("ms", instrumentUnits["parquetsharprust.writer.row_group.flush.duration"]);
        Assert.Equal("{row}", instrumentUnits["parquetsharprust.reader.rows"]);
        Assert.Equal("{call}", instrumentUnits["parquetsharprust.ffi.calls"]);

        Assert.Equal(200, counterTotals["parquetsharprust.writer.rows"]);
        Assert.True(counterTotals["parquetsharprust.writer.bytes.compressed"] > 0);
        Assert.True(counterTotals["parquetsharprust.writer.bytes.uncompressed"] > 0);
        Assert.Equal(200, counterTotals["parquetsharprust.reader.rows"]);
        Assert.True(counterTotals["parquetsharprust.ffi.calls"] >= 10);

        Assert.True(histogramMeasurements.TryGetValue("parquetsharprust.writer.row_group.flush.duration", out var flushDurations));
        Assert.Equal(2, flushDurations!.Count);
        Assert.All(flushDurations, d => Assert.True(d >= 0.0));
    }
}
