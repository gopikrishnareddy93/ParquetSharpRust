using System;
using System.IO;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Parquet.Schema;

namespace ParquetSharpRust.Benchmark;

public class DecimalWrite : WriteBenchmark
{
    public override void Initialize()
    {
        if (RowCount <= 0) throw new ArgumentOutOfRangeException(nameof(RowCount));
        _values = new decimal[RowCount];
        var random = new Random(123);
        for (var index = 0; index < RowCount; ++index)
            _values[index] = (random.Next(2) == 0 ? -1m : 1m) * random.Next() / 1000m;
    }

    [Benchmark]
    public override long Rust()
    {
        using var logical = LogicalType.Decimal(29, 3);
        using var properties = CreateRustProperties();
        using var file = new ParquetFileWriter(RustPath, new Column[] { new Column<decimal>("Value", logical) }, properties);
        PhaseCompleted?.Invoke("create");
        using var group = file.AppendRowGroup();
        group.NextColumn().LogicalWriter<decimal>(RustBufferLength).WriteBatch(_values);
        PhaseCompleted?.Invoke("decimal");
        file.Close();
        PhaseCompleted?.Invoke("close");
        return new FileInfo(RustPath).Length;
    }

    [Benchmark]
    public long RustWithoutDictionary() => WriteRustWithoutDictionary();

    [Benchmark(Baseline = true)]
    public override long ParquetSharp()
    {
        using var logical = global::ParquetSharp.LogicalType.Decimal(29, 3);
        using var builder = new global::ParquetSharp.WriterPropertiesBuilder();
        using var properties = builder.Compression((global::ParquetSharp.Compression)Compression)
            .DataPageVersion(global::ParquetSharp.ParquetDataPageVersion.V2).Build();
        using var file = new global::ParquetSharp.ParquetFileWriter(ReferencePath,
            new global::ParquetSharp.Column[] { new global::ParquetSharp.Column<decimal>("Value", logical) }, properties);
        PhaseCompleted?.Invoke("create");
        using var group = file.AppendRowGroup();
        group.NextColumn().LogicalWriter<decimal>().WriteBatch(_values);
        PhaseCompleted?.Invoke("decimal");
        file.Close();
        PhaseCompleted?.Invoke("close");
        return new FileInfo(ReferencePath).Length;
    }

    [Benchmark]
    public override async Task<long> ParquetDotNet()
    {
        var value = new DecimalDataField("Value", precision: 29, scale: 3,
            forceByteArrayEncoding: true, isNullable: false);
        var schema = new ParquetSchema(value);
        using (var stream = File.Create(DotNetPath))
        {
            await using var writer = await global::Parquet.ParquetWriter.CreateAsync(schema, stream, DotNetOptions);
            using var group = writer.CreateRowGroup();
            await group.WriteAsync<decimal>(value, _values);
            group.CompleteValidate();
        }
        return new FileInfo(DotNetPath).Length;
    }

    protected override void Validate(string path)
    {
        using var file = new global::ParquetSharp.ParquetFileReader(path);
        if (file.FileMetaData.NumRows != RowCount) throw new InvalidOperationException("Incorrect benchmark row count.");
        using var group = file.RowGroup(0);
        using var values = group.Column(0).LogicalReader<decimal>();
        Equal(_values, values.ReadAll(RowCount));
    }

    private decimal[] _values = Array.Empty<decimal>();
}
