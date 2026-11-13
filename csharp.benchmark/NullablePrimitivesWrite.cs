using System;
using System.IO;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Parquet.Schema;

namespace ParquetSharpRust.Benchmark;

public class NullablePrimitivesWrite : WriteBenchmark
{
    public override void Initialize()
    {
        if (RowCount <= 0) throw new ArgumentOutOfRangeException(nameof(RowCount));
        _int32 = new int?[RowCount];
        _int64 = new long?[RowCount];
        _double = new double?[RowCount];
        _boolean = new bool?[RowCount];
        _timestamp = new DateTime?[RowCount];
        for (var index = 0; index < RowCount; ++index)
        {
            if (index % 7 == 0) continue;
            _int32[index] = index % 1000;
            _int64[index] = index * 1000L;
            _double[index] = index * 0.125;
            _boolean[index] = (index & 1) == 0;
            _timestamp[index] = DateTime.UnixEpoch.AddSeconds(index);
        }
    }

    [Benchmark]
    public override long Rust()
    {
        using var properties = CreateRustProperties();
        using var file = new ParquetFileWriter(RustPath, new Column[]
        {
            new Column<int?>("Int32"),
            new Column<long?>("Int64"),
            new Column<double?>("Double"),
            new Column<bool?>("Boolean"),
            new Column<DateTime?>("Timestamp")
        }, properties);
        PhaseCompleted?.Invoke("create");
        using var group = file.AppendRowGroup();
        group.NextColumn().LogicalWriter<int?>(RustBufferLength).WriteBatch(_int32);
        PhaseCompleted?.Invoke("int32");
        group.NextColumn().LogicalWriter<long?>(RustBufferLength).WriteBatch(_int64);
        PhaseCompleted?.Invoke("int64");
        group.NextColumn().LogicalWriter<double?>(RustBufferLength).WriteBatch(_double);
        PhaseCompleted?.Invoke("double");
        group.NextColumn().LogicalWriter<bool?>(RustBufferLength).WriteBatch(_boolean);
        PhaseCompleted?.Invoke("boolean");
        group.NextColumn().LogicalWriter<DateTime?>(RustBufferLength).WriteBatch(_timestamp);
        PhaseCompleted?.Invoke("timestamp");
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
        using var file = new global::ParquetSharp.ParquetFileWriter(ReferencePath, new global::ParquetSharp.Column[]
        {
            new global::ParquetSharp.Column<int?>("Int32"),
            new global::ParquetSharp.Column<long?>("Int64"),
            new global::ParquetSharp.Column<double?>("Double"),
            new global::ParquetSharp.Column<bool?>("Boolean"),
            new global::ParquetSharp.Column<DateTime?>("Timestamp")
        }, properties);
        PhaseCompleted?.Invoke("create");
        using var group = file.AppendRowGroup();
        group.NextColumn().LogicalWriter<int?>().WriteBatch(_int32);
        PhaseCompleted?.Invoke("int32");
        group.NextColumn().LogicalWriter<long?>().WriteBatch(_int64);
        PhaseCompleted?.Invoke("int64");
        group.NextColumn().LogicalWriter<double?>().WriteBatch(_double);
        PhaseCompleted?.Invoke("double");
        group.NextColumn().LogicalWriter<bool?>().WriteBatch(_boolean);
        PhaseCompleted?.Invoke("boolean");
        group.NextColumn().LogicalWriter<DateTime?>().WriteBatch(_timestamp);
        PhaseCompleted?.Invoke("timestamp");
        file.Close();
        PhaseCompleted?.Invoke("close");
        return new FileInfo(ReferencePath).Length;
    }

    [Benchmark]
    public override async Task<long> ParquetDotNet()
    {
        var int32 = new DataField<int?>("Int32");
        var int64 = new DataField<long?>("Int64");
        var doubleField = new DataField<double?>("Double");
        var boolean = new DataField<bool?>("Boolean");
        var timestamp = new DateTimeDataField("Timestamp", DateTimeFormat.Timestamp,
            isAdjustedToUTC: true, unit: DateTimeTimeUnit.Micros, isNullable: true);
        var schema = new ParquetSchema(int32, int64, doubleField, boolean, timestamp);
        using (var stream = File.Create(DotNetPath))
        {
            await using var writer = await global::Parquet.ParquetWriter.CreateAsync(schema, stream, DotNetOptions);
            using var group = writer.CreateRowGroup();
            await group.WriteAsync<int>(int32, _int32);
            await group.WriteAsync<long>(int64, _int64);
            await group.WriteAsync<double>(doubleField, _double);
            await group.WriteAsync<bool>(boolean, _boolean);
            await group.WriteAsync<DateTime>(timestamp, _timestamp);
            group.CompleteValidate();
        }
        return new FileInfo(DotNetPath).Length;
    }

    protected override void Validate(string path)
    {
        using var file = new global::ParquetSharp.ParquetFileReader(path);
        if (file.FileMetaData.NumRows != RowCount) throw new InvalidOperationException("Incorrect benchmark row count.");
        using var group = file.RowGroup(0);
        using var int32 = group.Column(0).LogicalReader<int?>();
        using var int64 = group.Column(1).LogicalReader<long?>();
        using var doubleReader = group.Column(2).LogicalReader<double?>();
        using var boolean = group.Column(3).LogicalReader<bool?>();
        using var timestamp = group.Column(4).LogicalReader<DateTime?>();
        Equal(_int32, int32.ReadAll(RowCount));
        Equal(_int64, int64.ReadAll(RowCount));
        Equal(_double, doubleReader.ReadAll(RowCount));
        Equal(_boolean, boolean.ReadAll(RowCount));
        Equal(_timestamp, timestamp.ReadAll(RowCount));
    }

    private int?[] _int32 = Array.Empty<int?>();
    private long?[] _int64 = Array.Empty<long?>();
    private double?[] _double = Array.Empty<double?>();
    private bool?[] _boolean = Array.Empty<bool?>();
    private DateTime?[] _timestamp = Array.Empty<DateTime?>();
}
