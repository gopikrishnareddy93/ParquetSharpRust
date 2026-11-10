using System;
using System.IO;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Parquet.Schema;

namespace ParquetSharpRust.Benchmark;

public class FloatTimeSeriesWrite : WriteBenchmark
{
    public override void Initialize()
    {
        if (RowCount <= 0) throw new ArgumentOutOfRangeException(nameof(RowCount));
        _timestamps = new DateTime[RowCount];
        _ids = new int[RowCount];
        _values = new float[RowCount];
        var random = new Random(123);
        for (var index = 0; index < RowCount; ++index)
        {
            _timestamps[index] = DateTime.UnixEpoch.AddHours(index / 1000);
            _ids[index] = index % 1000;
            _values[index] = (float)random.NextDouble();
        }
    }

    [Benchmark]
    public override long Rust()
    {
        using var properties = CreateRustProperties();
        using var file = new ParquetFileWriter(RustPath, new Column[] {
            new Column<DateTime>("DateTime"), new Column<int>("ObjectId"), new Column<float>("Value")
        }, properties);
        PhaseCompleted?.Invoke("create");
        using var group = file.AppendRowGroup();
        group.NextColumn().LogicalWriter<DateTime>(RustBufferLength).WriteBatch(_timestamps);
        PhaseCompleted?.Invoke("timestamp");
        group.NextColumn().LogicalWriter<int>(RustBufferLength).WriteBatch(_ids);
        PhaseCompleted?.Invoke("id");
        group.NextColumn().LogicalWriter<float>(RustBufferLength).WriteBatch(_values);
        PhaseCompleted?.Invoke("value");
        file.Close();
        PhaseCompleted?.Invoke("close");
        return new FileInfo(RustPath).Length;
    }

    [Benchmark]
    public long RustWithoutDictionary() => WriteRustWithoutDictionary();

    [Benchmark(Baseline = true)]
    public override long ParquetSharp()
    {
        using var builder = new global::ParquetSharp.WriterPropertiesBuilder();
        using var properties = builder.Compression((global::ParquetSharp.Compression)Compression)
            .DataPageVersion(global::ParquetSharp.ParquetDataPageVersion.V2).Build();
        using var file = new global::ParquetSharp.ParquetFileWriter(ReferencePath, new global::ParquetSharp.Column[] {
            new global::ParquetSharp.Column<DateTime>("DateTime"), new global::ParquetSharp.Column<int>("ObjectId"), new global::ParquetSharp.Column<float>("Value")
        }, properties);
        PhaseCompleted?.Invoke("create");
        using var group = file.AppendRowGroup();
        group.NextColumn().LogicalWriter<DateTime>().WriteBatch(_timestamps);
        PhaseCompleted?.Invoke("timestamp");
        group.NextColumn().LogicalWriter<int>().WriteBatch(_ids);
        PhaseCompleted?.Invoke("id");
        group.NextColumn().LogicalWriter<float>().WriteBatch(_values);
        PhaseCompleted?.Invoke("value");
        file.Close();
        PhaseCompleted?.Invoke("close");
        return new FileInfo(ReferencePath).Length;
    }

    [Benchmark]
    public override async Task<long> ParquetDotNet()
    {
        var timestamp = new DateTimeDataField("DateTime", DateTimeFormat.Timestamp,
            isAdjustedToUTC: true, unit: DateTimeTimeUnit.Micros, isNullable: false);
        var id = new DataField<int>("ObjectId", false);
        var value = new DataField<float>("Value", false);
        var schema = new ParquetSchema(timestamp, id, value);
        using (var stream = File.Create(DotNetPath))
        {
            await using var writer = await global::Parquet.ParquetWriter.CreateAsync(schema, stream, DotNetOptions);
            using var group = writer.CreateRowGroup();
            await group.WriteAsync<DateTime>(timestamp, _timestamps);
            await group.WriteAsync<int>(id, _ids);
            await group.WriteAsync<float>(value, _values);
            group.CompleteValidate();
        }
        return new FileInfo(DotNetPath).Length;
    }

    protected override void Validate(string path)
    {
        using var file = new global::ParquetSharp.ParquetFileReader(path);
        if (file.FileMetaData.NumRows != RowCount) throw new InvalidOperationException("Incorrect benchmark row count.");
        using var group = file.RowGroup(0);
        using var timestamps = group.Column(0).LogicalReader<DateTime>();
        using var ids = group.Column(1).LogicalReader<int>();
        using var values = group.Column(2).LogicalReader<float>();
        Equal(_timestamps, timestamps.ReadAll(RowCount));
        Equal(_ids, ids.ReadAll(RowCount));
        Equal(_values, values.ReadAll(RowCount));
    }

    private DateTime[] _timestamps = Array.Empty<DateTime>();
    private int[] _ids = Array.Empty<int>();
    private float[] _values = Array.Empty<float>();
}
