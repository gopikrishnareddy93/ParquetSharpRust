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
        if (args.Length > 0 && (args[0] == "--probe" || args[0] == "--diagnose"))
        {
            var validWorkload = args.Length > 1 && (args[1] == "float" || args[1] == "decimal" || args[1] == "binary"
                || args[1] == "nullable" || args[1] == "temporal" || args[1] == "arrow");
            if ((args.Length != 4 && args.Length != 6) || !validWorkload
                || (args[2] != "rust" && args[2] != "reference" && args[2] != "parquetnet")
                || (args.Length == 6 && (args[0] != "--probe" || args[2] != "rust"))
                || (args[0] == "--diagnose" && args[2] == "parquetnet"))
                throw new ArgumentException("Usage: --probe float|decimal|binary|nullable|temporal|arrow rust|reference|parquetnet rowCount [rustDictionaryEnabled rustBufferLength]; --diagnose float|decimal|binary|nullable|temporal|arrow rust|reference rowCount");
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
            benchmark.Compression = Compression.Snappy;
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
                    Func<long> write = args[2] == "rust" ? benchmark.Rust : benchmark.ParquetSharp;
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
                var timer = Stopwatch.StartNew();
                var size = args[2] switch
                {
                    "rust" => benchmark.Rust(),
                    "reference" => benchmark.ParquetSharp(),
                    _ => await benchmark.ParquetDotNet()
                };
                timer.Stop();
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
                    managedAllocatedBytes = GC.GetTotalAllocatedBytes(true) - allocated,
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
}
