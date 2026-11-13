using System;
using System.IO;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Parquet.Schema;

namespace ParquetSharpRust.Benchmark;

public class StringBinaryWrite : WriteBenchmark
{
    public override void Initialize()
    {
        if (RowCount <= 0) throw new ArgumentOutOfRangeException(nameof(RowCount));
        _text = new string?[RowCount];
        _binary = new byte[]?[RowCount];
        for (var index = 0; index < RowCount; ++index)
        {
            if (index % 7 == 0) continue;
            _text[index] = index % 5 == 0 ? "" : $"value-{index % 1000}-\u00e9\u6f22";
            _binary[index] = index % 5 == 0 ? Array.Empty<byte>() : BitConverter.GetBytes(index % 1000);
        }
    }

    [Benchmark]
    public override long Rust()
    {
        using var properties = CreateRustProperties();
        using var file = new ParquetFileWriter(RustPath,
            new Column[] { new Column<string>("Text"), new Column<byte[]>("Binary") }, properties);
        PhaseCompleted?.Invoke("create");
        using var group = file.AppendRowGroup();
        group.NextColumn().LogicalWriter<string?>(RustBufferLength).WriteBatch(_text);
        PhaseCompleted?.Invoke("text");
        group.NextColumn().LogicalWriter<byte[]?>(RustBufferLength).WriteBatch(_binary);
        PhaseCompleted?.Invoke("binary");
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
        using var file = new global::ParquetSharp.ParquetFileWriter(ReferencePath,
            new global::ParquetSharp.Column[] { new global::ParquetSharp.Column<string>("Text"), new global::ParquetSharp.Column<byte[]>("Binary") }, properties);
        PhaseCompleted?.Invoke("create");
        using var group = file.AppendRowGroup();
        group.NextColumn().LogicalWriter<string?>().WriteBatch(_text);
        PhaseCompleted?.Invoke("text");
        group.NextColumn().LogicalWriter<byte[]?>().WriteBatch(_binary);
        PhaseCompleted?.Invoke("binary");
        file.Close();
        PhaseCompleted?.Invoke("close");
        return new FileInfo(ReferencePath).Length;
    }

    [Benchmark]
    public override async Task<long> ParquetDotNet()
    {
        var text = new DataField<string>("Text", true);
        var binary = new DataField<byte[]>("Binary", true);
        var schema = new ParquetSchema(text, binary);
        using (var stream = File.Create(DotNetPath))
        {
            await using var writer = await global::Parquet.ParquetWriter.CreateAsync(schema, stream, DotNetOptions);
            using var group = writer.CreateRowGroup();
            await group.WriteAsync(text, _text);
            await group.WriteAsync(binary, _binary);
            group.CompleteValidate();
        }
        return new FileInfo(DotNetPath).Length;
    }

    protected override void Validate(string path)
    {
        using var file = new global::ParquetSharp.ParquetFileReader(path);
        if (file.FileMetaData.NumRows != RowCount) throw new InvalidOperationException("Incorrect benchmark row count.");
        using var group = file.RowGroup(0);
        using var text = group.Column(0).LogicalReader<string?>();
        using var binary = group.Column(1).LogicalReader<byte[]?>();
        Equal(_text, text.ReadAll(RowCount));
        var actual = binary.ReadAll(RowCount);
        for (var index = 0; index < actual.Length; ++index)
        {
            if (_binary[index] == null)
            {
                if (actual[index] != null) throw new InvalidOperationException("Null binary changed.");
            }
            else
            {
                if (actual[index] == null) throw new InvalidOperationException("Binary value became null.");
                Equal(_binary[index]!, actual[index]!);
            }
        }
    }

    private string?[] _text = Array.Empty<string?>();
    private byte[]?[] _binary = Array.Empty<byte[]?>();
}
