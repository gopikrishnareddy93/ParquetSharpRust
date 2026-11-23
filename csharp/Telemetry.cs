using System;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;

namespace ParquetSharpRust;

public readonly record struct WriterMetricsSnapshot(
    long TotalRowsWritten,
    int RowGroupsFlushed,
    long TotalUncompressedBytes,
    long TotalCompressedBytes,
    long FfiWriteCalls,
    long ManagedStreamCallbacks,
    long ManagedStreamBytesWritten,
    TimeSpan TotalFlushDuration,
    long PeakEstimatedNativeMemoryBytes);

public readonly record struct ReaderMetricsSnapshot(
    long TotalRowsRead,
    int RowGroupsRead,
    int ColumnsRead,
    long TotalUncompressedBytes,
    long TotalCompressedBytes,
    long FfiReadCalls,
    long ManagedStreamBytesRead,
    TimeSpan TotalReadDuration);

public static class ParquetSharpRustTelemetry
{
    public const string MeterName = "ParquetSharpRust";

    internal static readonly Meter Meter = new(MeterName);

    internal static readonly Counter<long> WriterRows = Meter.CreateCounter<long>(
        "parquetsharprust.writer.rows",
        unit: "{row}",
        description: "Total number of rows written.");

    internal static readonly Counter<long> WriterBytesCompressed = Meter.CreateCounter<long>(
        "parquetsharprust.writer.bytes.compressed",
        unit: "By",
        description: "Total compressed bytes written.");

    internal static readonly Counter<long> WriterBytesUncompressed = Meter.CreateCounter<long>(
        "parquetsharprust.writer.bytes.uncompressed",
        unit: "By",
        description: "Total uncompressed bytes written.");

    internal static readonly Histogram<double> WriterRowGroupFlushDuration = Meter.CreateHistogram<double>(
        "parquetsharprust.writer.row_group.flush.duration",
        unit: "ms",
        description: "Duration of row group flushes in milliseconds.");

    internal static readonly Counter<long> ReaderRows = Meter.CreateCounter<long>(
        "parquetsharprust.reader.rows",
        unit: "{row}",
        description: "Total number of rows read.");

    internal static readonly Counter<long> FfiCalls = Meter.CreateCounter<long>(
        "parquetsharprust.ffi.calls",
        unit: "{call}",
        description: "Total number of FFI calls across the native boundary.");

#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Initialize()
    {
        _ = Meter;
    }
#pragma warning restore CA2255

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void RecordFfiCall()
    {
        if (FfiCalls.Enabled)
        {
            FfiCalls.Add(1);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void RecordWriterRows(long rows)
    {
        if (rows > 0 && WriterRows.Enabled)
        {
            WriterRows.Add(rows);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void RecordWriterRowGroupFlush(long uncompressedBytes, long compressedBytes, double durationMilliseconds)
    {
        if (uncompressedBytes > 0 && WriterBytesUncompressed.Enabled)
        {
            WriterBytesUncompressed.Add(uncompressedBytes);
        }
        if (compressedBytes > 0 && WriterBytesCompressed.Enabled)
        {
            WriterBytesCompressed.Add(compressedBytes);
        }
        if (WriterRowGroupFlushDuration.Enabled)
        {
            WriterRowGroupFlushDuration.Record(durationMilliseconds);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void RecordReaderRows(long rows)
    {
        if (rows > 0 && ReaderRows.Enabled)
        {
            ReaderRows.Add(rows);
        }
    }
}
