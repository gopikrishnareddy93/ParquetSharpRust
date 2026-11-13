using System;
using System.IO;
using System.Threading.Tasks;
using Apache.Arrow;
using Apache.Arrow.Types;
using BenchmarkDotNet.Attributes;
using Parquet.Schema;

namespace ParquetSharpRust.Benchmark;

public class ArrowRecordBatchWrite : WriteBenchmark
{
    public override void Initialize()
    {
        if (RowCount <= 0) throw new ArgumentOutOfRangeException(nameof(RowCount));
        _batch?.Dispose();
        _ids = new int[RowCount];
        _timestamps = new long[RowCount];
        _metrics = new double?[RowCount];
        _categories = new string?[RowCount];
        _payloads = new byte[]?[RowCount];

        var idBuilder = new Int32Array.Builder();
        var timestampBuilder = new Int64Array.Builder();
        var metricBuilder = new DoubleArray.Builder();
        var categoryBuilder = new StringArray.Builder();
        var payloadBuilder = new BinaryArray.Builder();

        idBuilder.Reserve(RowCount);
        timestampBuilder.Reserve(RowCount);
        metricBuilder.Reserve(RowCount);

        for (var index = 0; index < RowCount; ++index)
        {
            var id = index % 1000;
            var timestamp = index * 1000L;
            _ids[index] = id;
            _timestamps[index] = timestamp;
            idBuilder.Append(id);
            timestampBuilder.Append(timestamp);

            if (index % 7 == 0)
            {
                metricBuilder.AppendNull();
                categoryBuilder.AppendNull();
                payloadBuilder.AppendNull();
                continue;
            }

            var metric = index * 0.25;
            var category = index % 5 == 0 ? "" : $"cat-{index % 100}";
            var payload = index % 5 == 0 ? System.Array.Empty<byte>() : BitConverter.GetBytes(index % 1000);

            _metrics[index] = metric;
            _categories[index] = category;
            _payloads[index] = payload;

            metricBuilder.Append(metric);
            categoryBuilder.Append(category);
            payloadBuilder.Append(payload.AsSpan());
        }

        _schema = new Apache.Arrow.Schema(new[]
        {
            new Apache.Arrow.Field("Id", Int32Type.Default, nullable: false),
            new Apache.Arrow.Field("Timestamp", Int64Type.Default, nullable: false),
            new Apache.Arrow.Field("Metric", DoubleType.Default, nullable: true),
            new Apache.Arrow.Field("Category", StringType.Default, nullable: true),
            new Apache.Arrow.Field("Payload", BinaryType.Default, nullable: true)
        }, null);

        _batch = new RecordBatch(_schema, new IArrowArray[]
        {
            idBuilder.Build(),
            timestampBuilder.Build(),
            metricBuilder.Build(),
            categoryBuilder.Build(),
            payloadBuilder.Build()
        }, RowCount);
    }

    [Benchmark]
    public override long Rust()
    {
        using var properties = CreateRustProperties();
        using var writer = new ParquetSharpRust.Arrow.FileWriter(RustPath, _schema, properties);
        PhaseCompleted?.Invoke("create");
        writer.WriteRecordBatch(_batch);
        PhaseCompleted?.Invoke("write_batch");
        writer.Close();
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
        using var writer = new global::ParquetSharp.Arrow.FileWriter(ReferencePath, _schema, properties);
        PhaseCompleted?.Invoke("create");
        writer.WriteRecordBatch(_batch);
        PhaseCompleted?.Invoke("write_batch");
        writer.Close();
        PhaseCompleted?.Invoke("close");
        return new FileInfo(ReferencePath).Length;
    }

    [Benchmark]
    public override async Task<long> ParquetDotNet()
    {
        var id = new DataField<int>("Id", false);
        var timestamp = new DataField<long>("Timestamp", false);
        var metric = new DataField<double?>("Metric");
        var category = new DataField<string>("Category", true);
        var payload = new DataField<byte[]>("Payload", true);
        var schema = new ParquetSchema(id, timestamp, metric, category, payload);
        using (var stream = File.Create(DotNetPath))
        {
            await using var writer = await global::Parquet.ParquetWriter.CreateAsync(schema, stream, DotNetOptions);
            using var group = writer.CreateRowGroup();
            await group.WriteAsync<int>(id, _ids);
            await group.WriteAsync<long>(timestamp, _timestamps);
            await group.WriteAsync<double>(metric, _metrics);
            await group.WriteAsync(category, _categories);
            await group.WriteAsync(payload, _payloads);
            group.CompleteValidate();
        }
        return new FileInfo(DotNetPath).Length;
    }

    protected override void Validate(string path)
    {
        using var file = new global::ParquetSharp.ParquetFileReader(path);
        if (file.FileMetaData.NumRows != RowCount) throw new InvalidOperationException("Incorrect benchmark row count.");
        using var group = file.RowGroup(0);
        using var ids = group.Column(0).LogicalReader<int>();
        using var timestamps = group.Column(1).LogicalReader<long>();
        using var metrics = group.Column(2).LogicalReader<double?>();
        using var categories = group.Column(3).LogicalReader<string?>();
        using var payloads = group.Column(4).LogicalReader<byte[]?>();
        Equal(_ids, ids.ReadAll(RowCount));
        Equal(_timestamps, timestamps.ReadAll(RowCount));
        Equal(_metrics, metrics.ReadAll(RowCount));
        Equal(_categories, categories.ReadAll(RowCount));
        var actualPayloads = payloads.ReadAll(RowCount);
        for (var index = 0; index < actualPayloads.Length; ++index)
        {
            if (_payloads[index] == null)
            {
                if (actualPayloads[index] != null) throw new InvalidOperationException("Null binary changed.");
            }
            else
            {
                if (actualPayloads[index] == null) throw new InvalidOperationException("Binary value became null.");
                Equal(_payloads[index]!, actualPayloads[index]!);
            }
        }
    }

    public override void Cleanup()
    {
        _batch?.Dispose();
        _batch = null!;
        base.Cleanup();
    }

    private Apache.Arrow.Schema _schema = null!;
    private RecordBatch _batch = null!;
    private int[] _ids = System.Array.Empty<int>();
    private long[] _timestamps = System.Array.Empty<long>();
    private double?[] _metrics = System.Array.Empty<double?>();
    private string?[] _categories = System.Array.Empty<string?>();
    private byte[]?[] _payloads = System.Array.Empty<byte[]?>();
}
