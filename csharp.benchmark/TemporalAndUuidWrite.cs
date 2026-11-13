using System;
using System.IO;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Parquet.Schema;

namespace ParquetSharpRust.Benchmark;

public class TemporalAndUuidWrite : WriteBenchmark
{
    public override void Initialize()
    {
        if (RowCount <= 0) throw new ArgumentOutOfRangeException(nameof(RowCount));
        global::ParquetSharp.LogicalTypeFactory.Default.DateAsDateOnly = true;
        global::ParquetSharp.LogicalTypeFactory.Default.TimeAsTimeOnly = true;
        _dates = new DateOnly[RowCount];
        _times = new TimeOnly[RowCount];
        _uuids = new Guid[RowCount];
        for (var index = 0; index < RowCount; ++index)
        {
            _dates[index] = DateOnly.FromDayNumber(730000 + (index % 36500));
            _times[index] = new TimeOnly((index * 1000L * 10L) % TimeOnly.MaxValue.Ticks);
            _uuids[index] = new Guid(index, (short)(index >> 16), (short)(index >> 24),
                0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, (byte)(index & 0xFF));
        }
    }

    [Benchmark]
    public override long Rust()
    {
        using var properties = CreateRustProperties();
        using var file = new ParquetFileWriter(RustPath, new Column[]
        {
            new Column<DateOnly>("Date"),
            new Column<TimeOnly>("Time"),
            new Column<Guid>("Uuid")
        }, properties);
        PhaseCompleted?.Invoke("create");
        using var group = file.AppendRowGroup();
        group.NextColumn().LogicalWriter<DateOnly>(RustBufferLength).WriteBatch(_dates);
        PhaseCompleted?.Invoke("date");
        group.NextColumn().LogicalWriter<TimeOnly>(RustBufferLength).WriteBatch(_times);
        PhaseCompleted?.Invoke("time");
        group.NextColumn().LogicalWriter<Guid>(RustBufferLength).WriteBatch(_uuids);
        PhaseCompleted?.Invoke("uuid");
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
            new global::ParquetSharp.Column<DateOnly>("Date"),
            new global::ParquetSharp.Column<TimeOnly>("Time"),
            new global::ParquetSharp.Column<Guid>("Uuid")
        }, properties);
        PhaseCompleted?.Invoke("create");
        using var group = file.AppendRowGroup();
        group.NextColumn().LogicalWriter<DateOnly>().WriteBatch(_dates);
        PhaseCompleted?.Invoke("date");
        group.NextColumn().LogicalWriter<TimeOnly>().WriteBatch(_times);
        PhaseCompleted?.Invoke("time");
        group.NextColumn().LogicalWriter<Guid>().WriteBatch(_uuids);
        PhaseCompleted?.Invoke("uuid");
        file.Close();
        PhaseCompleted?.Invoke("close");
        return new FileInfo(ReferencePath).Length;
    }

    [Benchmark]
    public override async Task<long> ParquetDotNet()
    {
        var date = new DataField<DateOnly>("Date", false);
        var time = new TimeDataField("Time", TimeUnitPrecision.Micros, false);
        var uuid = new DataField<Guid>("Uuid", false);
        var schema = new ParquetSchema(date, time, uuid);
        var timeMicros = new long[_times.Length];
        for (var index = 0; index < _times.Length; ++index)
            timeMicros[index] = _times[index].Ticks / (TimeSpan.TicksPerMillisecond / 1000);
        using (var stream = File.Create(DotNetPath))
        {
            await using var writer = await global::Parquet.ParquetWriter.CreateAsync(schema, stream, DotNetOptions);
            using var group = writer.CreateRowGroup();
            await group.WriteAsync<DateOnly>(date, _dates);
            await group.WriteAsync<long>(time, timeMicros);
            await group.WriteAsync<Guid>(uuid, _uuids);
            group.CompleteValidate();
        }
        return new FileInfo(DotNetPath).Length;
    }

    protected override void Validate(string path)
    {
        using var file = new global::ParquetSharp.ParquetFileReader(path);
        if (file.FileMetaData.NumRows != RowCount) throw new InvalidOperationException("Incorrect benchmark row count.");
        using var group = file.RowGroup(0);
        using var dates = group.Column(0).LogicalReader<DateOnly>();
        using var times = group.Column(1).LogicalReader<TimeOnly>();
        using var uuids = group.Column(2).LogicalReader<Guid>();
        Equal(_dates, dates.ReadAll(RowCount));
        Equal(_times, times.ReadAll(RowCount));
        Equal(_uuids, uuids.ReadAll(RowCount));
    }

    private DateOnly[] _dates = Array.Empty<DateOnly>();
    private TimeOnly[] _times = Array.Empty<TimeOnly>();
    private Guid[] _uuids = Array.Empty<Guid>();
}
