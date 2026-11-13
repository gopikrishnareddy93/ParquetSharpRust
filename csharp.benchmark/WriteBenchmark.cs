using System;
using System.IO;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace ParquetSharpRust.Benchmark;

[MemoryDiagnoser]
public abstract class WriteBenchmark
{
    internal Action<string>? PhaseCompleted { get; set; }
    internal bool? RustDictionaryEnabled { get; set; }
    internal int RustBufferLength { get; set; } = 4096;

    internal WriterProperties CreateRustProperties()
    {
        using var builder = new WriterPropertiesBuilder().Compression(Compression);
        if (RustDictionaryEnabled == true) builder.EnableDictionary();
        else if (RustDictionaryEnabled == false) builder.DisableDictionary();
        return builder.Build();
    }

    internal long WriteRustAndValidate()
    {
        var size = Rust();
        Validate(RustPath);
        return size;
    }

    protected long WriteRustWithoutDictionary()
    {
        var previous = RustDictionaryEnabled;
        RustDictionaryEnabled = false;
        try { return Rust(); }
        finally { RustDictionaryEnabled = previous; }
    }
    [Params(10000, 100000)]
    public int RowCount { get; set; }

    [Params(Compression.Uncompressed, Compression.Snappy)]
    public Compression Compression { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        Initialize();
        Rust();
        ParquetSharp();
        ParquetDotNet().GetAwaiter().GetResult();
        Validate(RustPath);
        Validate(ReferencePath);
        Validate(DotNetPath);
        WriteRustWithoutDictionary();
        Validate(RustPath);
    }

    public abstract void Initialize();

    public abstract long Rust();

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
