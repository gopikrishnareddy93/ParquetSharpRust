using System;
using System.IO;
using System.Linq;
using BenchmarkDotNet.Attributes;

namespace ParquetSharpRust.Benchmark;

[MemoryDiagnoser]
public class ReadBenchmark
{
    private readonly string _filePath = Path.Combine(Path.GetTempPath(), $"psr-read-bench-{Guid.NewGuid():N}.parquet");

    private long[] _idBuffer = Array.Empty<long>();
    private double[] _priceBuffer = Array.Empty<double>();
    private int[] _quantityBuffer = Array.Empty<int>();
    private bool[] _flagBuffer = Array.Empty<bool>();
    private string[] _categoryBuffer = Array.Empty<string>();
    private int?[] _nullableScoreBuffer = Array.Empty<int?>();

    [Params(10_000, 100_000)]
    public int RowCount { get; set; } = 100_000;

    [Params(Compression.Uncompressed, Compression.Snappy)]
    public Compression Compression { get; set; } = Compression.Snappy;

    [GlobalSetup]
    public void Setup()
    {
        var ids = Enumerable.Range(0, RowCount).Select(i => (long)i).ToArray();
        var prices = Enumerable.Range(0, RowCount).Select(i => i * 1.25).ToArray();
        var quantities = Enumerable.Range(0, RowCount).Select(i => i % 1000).ToArray();
        var flags = Enumerable.Range(0, RowCount).Select(i => (i & 1) == 0).ToArray();
        var categories = Enumerable.Range(0, RowCount).Select(i => $"category_{i % 64}").ToArray();
        var nullableScores = Enumerable.Range(0, RowCount).Select(i => i % 5 == 0 ? (int?)null : i * 10).ToArray();

        _idBuffer = new long[RowCount];
        _priceBuffer = new double[RowCount];
        _quantityBuffer = new int[RowCount];
        _flagBuffer = new bool[RowCount];
        _categoryBuffer = new string[RowCount];
        _nullableScoreBuffer = new int?[RowCount];

        var columns = new Column[]
        {
            new Column<long>("id"),
            new Column<double>("price"),
            new Column<int>("quantity"),
            new Column<bool>("is_active"),
            new Column<string>("category"),
            new Column<int?>("nullable_score")
        };

        using var writer = new ParquetFileWriter(_filePath, columns, Compression);
        using var rg = writer.AppendRowGroup();
        using (var w = rg.NextColumn().LogicalWriter<long>()) w.WriteBatch(ids);
        using (var w = rg.NextColumn().LogicalWriter<double>()) w.WriteBatch(prices);
        using (var w = rg.NextColumn().LogicalWriter<int>()) w.WriteBatch(quantities);
        using (var w = rg.NextColumn().LogicalWriter<bool>()) w.WriteBatch(flags);
        using (var w = rg.NextColumn().LogicalWriter<string>()) w.WriteBatch(categories);
        using (var w = rg.NextColumn().LogicalWriter<int?>()) w.WriteBatch(nullableScores);
        writer.Close();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        if (File.Exists(_filePath))
        {
            File.Delete(_filePath);
        }
    }

    [Benchmark]
    public long ParquetSharpRust_Read()
    {
        using var reader = new ParquetFileReader(_filePath);
        long total = 0;
        for (var r = 0; r < reader.FileMetaData.NumRowGroups; ++r)
        {
            using var rg = reader.RowGroup(r);
            var n = checked((int)rg.MetaData.NumRows);
            using (var c0 = rg.Column(0).LogicalReader<long>()) total += c0.ReadBatch(_idBuffer.AsSpan(0, n));
            using (var c1 = rg.Column(1).LogicalReader<double>()) total += c1.ReadBatch(_priceBuffer.AsSpan(0, n));
            using (var c2 = rg.Column(2).LogicalReader<int>()) total += c2.ReadBatch(_quantityBuffer.AsSpan(0, n));
            using (var c3 = rg.Column(3).LogicalReader<bool>()) total += c3.ReadBatch(_flagBuffer.AsSpan(0, n));
            using (var c4 = rg.Column(4).LogicalReader<string>()) total += c4.ReadBatch(_categoryBuffer.AsSpan(0, n));
            using (var c5 = rg.Column(5).LogicalReader<int?>()) total += c5.ReadBatch(_nullableScoreBuffer.AsSpan(0, n));
        }
        return total;
    }

    [Benchmark(Baseline = true)]
    public long ParquetSharp_Read()
    {
        using var reader = new global::ParquetSharp.ParquetFileReader(_filePath);
        long total = 0;
        for (var r = 0; r < reader.FileMetaData.NumRowGroups; ++r)
        {
            using var rg = reader.RowGroup(r);
            var n = checked((int)rg.MetaData.NumRows);
            using (var c0 = rg.Column(0).LogicalReader<long>()) total += c0.ReadBatch(_idBuffer.AsSpan(0, n));
            using (var c1 = rg.Column(1).LogicalReader<double>()) total += c1.ReadBatch(_priceBuffer.AsSpan(0, n));
            using (var c2 = rg.Column(2).LogicalReader<int>()) total += c2.ReadBatch(_quantityBuffer.AsSpan(0, n));
            using (var c3 = rg.Column(3).LogicalReader<bool>()) total += c3.ReadBatch(_flagBuffer.AsSpan(0, n));
            using (var c4 = rg.Column(4).LogicalReader<string>()) total += c4.ReadBatch(_categoryBuffer.AsSpan(0, n));
            using (var c5 = rg.Column(5).LogicalReader<int?>()) total += c5.ReadBatch(_nullableScoreBuffer.AsSpan(0, n));
        }
        return total;
    }
}
