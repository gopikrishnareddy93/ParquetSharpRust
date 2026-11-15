using System;
using BenchmarkDotNet.Attributes;

namespace ParquetSharpRust.Benchmark;

[MemoryDiagnoser]
public class RustWriterTuning
{
    [Params("float", "decimal", "binary", "nullable", "temporal", "arrow")]
    public string Workload { get; set; } = "float";

    [Params(true, false)]
    public bool Dictionary { get; set; }

    [Params(4096, 65536)]
    public int BufferLength { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _workload = Workload switch
        {
            "float" => new FloatTimeSeriesWrite(),
            "decimal" => new DecimalWrite(),
            "binary" => new StringBinaryWrite(),
            "nullable" => new NullablePrimitivesWrite(),
            "temporal" => new TemporalAndUuidWrite(),
            "arrow" => new ArrowRecordBatchWrite(),
            _ => throw new ArgumentException("Unknown tuning workload.")
        };
        _workload.RowCount = 100000;
        _workload.Compression = Compression.Snappy;
        _workload.RustDictionaryEnabled = Dictionary;
        _workload.RustBufferLength = BufferLength;
        _workload.Initialize();
        _workload.WriteRustAndValidate();
    }

    [Benchmark]
    public long Write() => _workload.ParquetSharpRust();

    [GlobalCleanup]
    public void Cleanup() => _workload.Cleanup();

    private WriteBenchmark _workload = null!;
}
