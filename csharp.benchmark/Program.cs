using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using BenchmarkDotNet.Running;

namespace ParquetSharpRust.Benchmark;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--probe-read")
        {
            var rows = args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 100_000;
            RunReadProbe(rows);
            return;
        }
        if (args.Length > 0 && (args[0] == "--probe" || args[0] == "--diagnose"))
        {
            var validWorkload = args.Length > 1 && (args[1] == "float" || args[1] == "decimal" || args[1] == "binary"
                || args[1] == "nullable" || args[1] == "temporal" || args[1] == "arrow");
            if ((args.Length != 4 && args.Length != 5 && args.Length != 6) || !validWorkload
                || (args[2] != "rust" && args[2] != "reference" && args[2] != "parquetnet")
                || (args.Length == 5 && args[0] != "--probe")
                || (args.Length == 6 && (args[0] != "--probe" || args[2] != "rust"))
                || (args[0] == "--diagnose" && args[2] == "parquetnet"))
                throw new ArgumentException("Usage: --probe float|decimal|binary|nullable|temporal|arrow rust|reference|parquetnet rowCount [compression | rustDictionaryEnabled rustBufferLength]; --diagnose float|decimal|binary|nullable|temporal|arrow rust|reference rowCount");
            WriteBenchmark benchmark = args[1] switch
            {
                "float" => new FloatTimeSeriesWrite(),
                "decimal" => new DecimalWrite(),
                "binary" => new StringBinaryWrite(),
                "nullable" => new NullablePrimitivesWrite(),
                "temporal" => new TemporalAndUuidWrite(),
                _ => new ArrowRecordBatchWrite()
            };
            benchmark.RowCount = int.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture);
            benchmark.Compression = args.Length == 5
                ? Enum.Parse<Compression>(args[4], ignoreCase: true)
                : Compression.Snappy;
            if (args.Length == 6)
            {
                benchmark.RustDictionaryEnabled = bool.Parse(args[4]);
                benchmark.RustBufferLength = int.Parse(args[5], System.Globalization.CultureInfo.InvariantCulture);
                if (benchmark.RustBufferLength <= 0) throw new ArgumentOutOfRangeException(nameof(args), "Buffer length must be positive.");
            }
            benchmark.Initialize();
            try
            {
                if (args[0] == "--diagnose")
                {
                    Func<long> write = args[2] == "rust" ? benchmark.ParquetSharpRust : benchmark.ParquetSharp;
                    for (var warmup = 0; warmup < 5; ++warmup) write();
                    var samples = new List<object>();
                    for (var iteration = 0; iteration < 5; ++iteration)
                    {
                        var previous = Stopwatch.GetTimestamp();
                        var previousAllocation = GC.GetAllocatedBytesForCurrentThread();
                        benchmark.PhaseCompleted = phase =>
                        {
                            var now = Stopwatch.GetTimestamp();
                            var allocation = GC.GetAllocatedBytesForCurrentThread();
                            samples.Add(new
                            {
                                iteration,
                                phase,
                                milliseconds = Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds,
                                managedBytes = allocation - previousAllocation
                            });
                            previous = Stopwatch.GetTimestamp();
                            previousAllocation = GC.GetAllocatedBytesForCurrentThread();
                        };
                        write();
                    }
                    benchmark.PhaseCompleted = null;
                    Console.WriteLine(JsonSerializer.Serialize(new { workload = args[1], backend = args[2], rows = benchmark.RowCount, samples }));
                    return;
                }
                var allocated = GC.GetTotalAllocatedBytes(true);
                MemoryPool.ResetNativePeakMemory();
                var rustLiveBefore = MemoryPool.NativeBytesAllocated;
                var psPool = global::ParquetSharp.MemoryPool.GetDefaultMemoryPool();
                var psLiveBefore = psPool.BytesAllocated;
                var timer = Stopwatch.StartNew();
                var size = args[2] switch
                {
                    "rust" => benchmark.ParquetSharpRust(),
                    "reference" => benchmark.ParquetSharp(),
                    _ => await benchmark.ParquetDotNet()
                };
                timer.Stop();
                var coldManagedBytes = GC.GetTotalAllocatedBytes(true) - allocated;
                var coldNativePeakBytes = args[2] switch
                {
                    "rust" => Math.Max(0, MemoryPool.NativeMaxMemory - rustLiveBefore),
                    "reference" => Math.Max(0, psPool.MaxMemory - psLiveBefore),
                    _ => 0L
                };
                var warm = benchmark.MeasureMemory(args[2], benchmark.RustDictionaryEnabled);
                using var process = Process.GetCurrentProcess();
                process.Refresh();
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    workload = args[1],
                    backend = args[2],
                    rows = benchmark.RowCount,
                    dictionaryEnabled = args[2] == "rust" ? benchmark.RustDictionaryEnabled : (bool?)null,
                    bufferLength = args[2] == "rust" ? benchmark.RustBufferLength : (int?)null,
                    elapsedMilliseconds = timer.Elapsed.TotalMilliseconds,
                    fileBytes = size,
                    managedAllocatedBytes = coldManagedBytes,
                    warmManagedAllocatedBytes = warm.WarmManagedAllocatedBytes,
                    nativePeakBytes = coldNativePeakBytes > 0 ? coldNativePeakBytes : warm.NativePeakBytes,
                    peakWorkingSetBytes = process.PeakWorkingSet64,
                    privateBytes = process.PrivateMemorySize64
                }));
            }
            finally { benchmark.Cleanup(); }
            return;
        }
        var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args).ToArray();
        if (summaries.Length == 0 || summaries.Any(summary => summary.HasCriticalValidationErrors
            || summary.Reports.Any(report => !report.Success)))
            throw new InvalidOperationException("Benchmark selection, validation, or execution failed.");
    }

    private static void RunReadProbe(int rowCount)
    {
        var benchmark = new NullablePrimitivesWrite { RowCount = rowCount, Compression = Compression.Uncompressed, RustDictionaryEnabled = false };
        benchmark.Initialize();
        try
        {
            var fileBytes = benchmark.ParquetSharpRust();
            var path = benchmark.GetType()
                .GetField("RustPath", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(benchmark) as string ?? throw new InvalidOperationException("RustPath not found");

            object MeasureScenario(string name, Action action)
            {
                for (var w = 0; w < 3; w++) action();

                MemoryPool.ResetNativePeakMemory();
                var rustLiveBefore = MemoryPool.NativeBytesAllocated;
                var managedBefore = GC.GetAllocatedBytesForCurrentThread();
                action();
                var warmManagedAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - managedBefore;
                var nativePeakBytes = Math.Max(0, MemoryPool.NativeMaxMemory - rustLiveBefore);

                const int iterations = 10;
                var sw = Stopwatch.StartNew();
                for (var i = 0; i < iterations; i++) action();
                sw.Stop();

                return new
                {
                    scenario = name,
                    rows = rowCount,
                    fileBytes,
                    elapsedMilliseconds = Math.Round(sw.Elapsed.TotalMilliseconds / iterations, 3),
                    warmManagedAllocatedBytes,
                    nativePeakBytes
                };
            }

            var results = new[]
            {
                MeasureScenario("path_open_only", () =>
                {
                    using var reader = new ParquetFileReader(path);
                    _ = reader.FileMetaData.NumRows;
                }),
                MeasureScenario("path_read_1_of_5_cols", () =>
                {
                    using var reader = new ParquetFileReader(path);
                    using var rg = reader.RowGroup(0);
                    using var c0 = rg.Column(0).LogicalReader<int?>();
                    _ = c0.ReadAll(rowCount);
                }),
                MeasureScenario("path_read_5_of_5_cols", () =>
                {
                    using var reader = new ParquetFileReader(path);
                    using var rg = reader.RowGroup(0);
                    using var c0 = rg.Column(0).LogicalReader<int?>();
                    using var c1 = rg.Column(1).LogicalReader<long?>();
                    using var c2 = rg.Column(2).LogicalReader<double?>();
                    using var c3 = rg.Column(3).LogicalReader<bool?>();
                    using var c4 = rg.Column(4).LogicalReader<DateTime?>();
                    _ = c0.ReadAll(rowCount);
                    _ = c1.ReadAll(rowCount);
                    _ = c2.ReadAll(rowCount);
                    _ = c3.ReadAll(rowCount);
                    _ = c4.ReadAll(rowCount);
                }),
                MeasureScenario("stream_read_1_of_5_cols", () =>
                {
                    using var fs = System.IO.File.OpenRead(path);
                    using var reader = new ParquetFileReader(fs);
                    using var rg = reader.RowGroup(0);
                    using var c0 = rg.Column(0).LogicalReader<int?>();
                    _ = c0.ReadAll(rowCount);
                })
            };

            Console.WriteLine(JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        }
        finally
        {
            benchmark.Cleanup();
        }
    }
}
