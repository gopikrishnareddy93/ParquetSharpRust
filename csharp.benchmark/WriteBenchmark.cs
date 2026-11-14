using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;

namespace ParquetSharpRust.Benchmark;

[MemoryDiagnoser]
[Config(typeof(BenchmarkConfig))]
public abstract class WriteBenchmark
{
    private sealed class BenchmarkConfig : ManualConfig
    {
        public BenchmarkConfig()
        {
            AddColumn(new NativePeakColumn());
            HideColumns("Ratio", "RatioSD", "Alloc Ratio");
        }
    }

    internal readonly record struct MemorySample(
        long WarmManagedAllocatedBytes,
        long NativePeakBytes);

    private sealed class NativePeakColumn : IColumn
    {
        private static readonly ConcurrentDictionary<string, MemorySample> Cache = new();

        public string Id => nameof(NativePeakColumn);
        public string ColumnName => "NativePeak";
        public bool AlwaysShow => true;
        public ColumnCategory Category => ColumnCategory.Metric;
        public int PriorityInCategory => 1;
        public bool IsNumeric => true;
        public UnitType UnitType => UnitType.Size;
        public string Legend => "Peak live bytes allocated on the native heap during the operation";

        public bool IsDefault(Summary summary, BenchmarkCase benchmarkCase) => false;
        public bool IsAvailable(Summary summary) => true;
        public string GetValue(Summary summary, BenchmarkCase benchmarkCase) =>
            GetValue(summary, benchmarkCase, SummaryStyle.Default);

        public string GetValue(Summary summary, BenchmarkCase benchmarkCase, SummaryStyle style)
        {
            var key = $"{benchmarkCase.Descriptor.Type.FullName}:{benchmarkCase.Descriptor.WorkloadMethod.Name}:{benchmarkCase.Parameters["RowCount"]}:{benchmarkCase.Parameters["Compression"]}";
            var sample = Cache.GetOrAdd(key, _ => MeasureCase(benchmarkCase));
            return FormatBytes(sample.NativePeakBytes);
        }

        private static MemorySample MeasureCase(BenchmarkCase benchmarkCase)
        {
            var rowCount = (int)benchmarkCase.Parameters["RowCount"]!;
            var compression = (Compression)benchmarkCase.Parameters["Compression"]!;
            var methodName = benchmarkCase.Descriptor.WorkloadMethod.Name;

            if (methodName == nameof(ParquetSharp))
            {
                var probed = TryProbeReferenceInSubprocess(benchmarkCase.Descriptor.Type, rowCount, compression);
                if (probed.HasValue)
                    return probed.Value;
            }

            var instance = (WriteBenchmark)Activator.CreateInstance(benchmarkCase.Descriptor.Type)!;
            instance.RowCount = rowCount;
            instance.Compression = compression;
            instance.Initialize();
            try
            {
                return methodName switch
                {
                    nameof(ParquetSharpRust) => instance.MeasureMemory("rust", dictionaryEnabled: null),
                    nameof(ParquetSharp) => instance.MeasureMemory("reference", dictionaryEnabled: null),
                    nameof(ParquetDotNet) => instance.MeasureMemory("parquetnet", dictionaryEnabled: null),
                    _ => default
                };
            }
            finally
            {
                instance.Cleanup();
            }
        }

        private static MemorySample? TryProbeReferenceInSubprocess(Type benchmarkType, int rowCount, Compression compression)
        {
            var workload = benchmarkType.Name switch
            {
                nameof(FloatTimeSeriesWrite) => "float",
                nameof(DecimalWrite) => "decimal",
                nameof(StringBinaryWrite) => "binary",
                nameof(NullablePrimitivesWrite) => "nullable",
                nameof(TemporalAndUuidWrite) => "temporal",
                nameof(ArrowRecordBatchWrite) => "arrow",
                _ => null
            };
            var exePath = Environment.ProcessPath;
            var assemblyPath = typeof(WriteBenchmark).Assembly.Location;
            if (workload == null || string.IsNullOrEmpty(exePath))
                return null;

            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            if (exePath.EndsWith("dotnet", StringComparison.OrdinalIgnoreCase)
                || exePath.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                startInfo.ArgumentList.Add(assemblyPath);
            }
            startInfo.ArgumentList.Add("--probe");
            startInfo.ArgumentList.Add(workload);
            startInfo.ArgumentList.Add("reference");
            startInfo.ArgumentList.Add(rowCount.ToString(CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add(compression.ToString());

            using var process = Process.Start(startInfo);
            if (process == null) return null;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
                return null;

            using var doc = JsonDocument.Parse(output.Trim());
            var root = doc.RootElement;
            return new MemorySample(
                root.GetProperty("warmManagedAllocatedBytes").GetInt64(),
                root.GetProperty("nativePeakBytes").GetInt64());
        }
    }

    internal static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        if (bytes < 1024) return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
        if (bytes < 1024 * 1024) return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:F2} KB");
        return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):F2} MB");
    }

    internal MemorySample MeasureMemory(string backend, bool? dictionaryEnabled)
    {
        var previousDict = RustDictionaryEnabled;
        if (dictionaryEnabled.HasValue)
            RustDictionaryEnabled = dictionaryEnabled;

        try
        {
            Action invoke = backend switch
            {
                "rust" => () => ParquetSharpRust(),
                "reference" => () => ParquetSharp(),
                _ => () => ParquetDotNet().GetAwaiter().GetResult()
            };

            // Warmup once so one-time initialization and pool population do not skew steady-state metrics.
            invoke();

            var psPool = global::ParquetSharp.MemoryPool.GetDefaultMemoryPool();
            var psLiveBefore = psPool.BytesAllocated;
            var psMaxBefore = psPool.MaxMemory;
            long psMaxObservedLive = 0;

            var previousPhase = PhaseCompleted;
            if (backend == "reference")
            {
                PhaseCompleted = phase =>
                {
                    var live = Math.Max(0, psPool.BytesAllocated - psLiveBefore);
                    if (live > psMaxObservedLive) psMaxObservedLive = live;
                    previousPhase?.Invoke(phase);
                };
            }

            MemoryPool.ResetNativePeakMemory();
            var rustLiveBefore = MemoryPool.NativeBytesAllocated;
            var managedBefore = GC.GetAllocatedBytesForCurrentThread();

            try
            {
                invoke();
            }
            finally
            {
                PhaseCompleted = previousPhase;
            }

            var managedDelta = GC.GetAllocatedBytesForCurrentThread() - managedBefore;
            if (backend == "rust")
            {
                var nativePeak = Math.Max(0, MemoryPool.NativeMaxMemory - rustLiveBefore);
                return new MemorySample(managedDelta, nativePeak);
            }

            if (backend == "reference")
            {
                var psMaxAfter = psPool.MaxMemory;
                var nativePeak = psMaxAfter > psMaxBefore
                    ? psMaxAfter - psLiveBefore
                    : (psMaxObservedLive > 0 ? psMaxObservedLive : Math.Max(0, psMaxAfter - psLiveBefore));
                return new MemorySample(managedDelta, nativePeak);
            }

            return new MemorySample(managedDelta, 0);
        }
        finally
        {
            RustDictionaryEnabled = previousDict;
        }
    }

    internal Action<string>? PhaseCompleted { get; set; }
    internal bool? RustDictionaryEnabled { get; set; }
    internal int RustBufferLength { get; set; } = 4096;
    protected virtual bool? DefaultRustDictionaryEnabled => null;

    internal WriterProperties CreateRustProperties()
    {
        using var builder = new WriterPropertiesBuilder().Compression(Compression);
        var dictionaryEnabled = RustDictionaryEnabled ?? DefaultRustDictionaryEnabled;
        if (dictionaryEnabled == true) builder.EnableDictionary();
        else if (dictionaryEnabled == false) builder.DisableDictionary();
        return builder.Build();
    }

    internal long WriteRustAndValidate()
    {
        var size = ParquetSharpRust();
        Validate(RustPath);
        return size;
    }

    [Params(10000, 100000)]
    public int RowCount { get; set; }

    [Params(Compression.Uncompressed, Compression.Snappy)]
    public Compression Compression { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        Initialize();
        ParquetSharpRust();
        ParquetSharp();
        ParquetDotNet().GetAwaiter().GetResult();
        Validate(RustPath);
        Validate(ReferencePath);
        Validate(DotNetPath);
    }

    public abstract void Initialize();

    public abstract long ParquetSharpRust();

    public abstract long ParquetSharp();

    public abstract Task<long> ParquetDotNet();

    protected global::Parquet.ParquetOptions DotNetOptions => new global::Parquet.ParquetOptions
    {
        CompressionMethod = Compression switch
        {
            Compression.Uncompressed => global::Parquet.CompressionMethod.None,
            Compression.Snappy => global::Parquet.CompressionMethod.Snappy,
            _ => throw new NotSupportedException($"Unsupported benchmark compression: {Compression}.")
        }
    };

    protected abstract void Validate(string path);

    [GlobalCleanup]
    public virtual void Cleanup()
    {
        File.Delete(RustPath);
        File.Delete(ReferencePath);
        File.Delete(DotNetPath);
    }

    protected static void Equal<T>(T[] expected, T[] actual)
    {
        if (!expected.AsSpan().SequenceEqual(actual))
            throw new InvalidOperationException($"Benchmark output differs for {typeof(T)}.");
    }

    protected readonly string RustPath = Path.Combine(Path.GetTempPath(), $"psr-benchmark-{Guid.NewGuid():N}.parquet");
    protected readonly string ReferencePath = Path.Combine(Path.GetTempPath(), $"ps-benchmark-{Guid.NewGuid():N}.parquet");
    protected readonly string DotNetPath = Path.Combine(Path.GetTempPath(), $"pn-benchmark-{Guid.NewGuid():N}.parquet");
}
