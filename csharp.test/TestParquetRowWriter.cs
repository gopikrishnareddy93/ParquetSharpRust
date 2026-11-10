using System;
using System.Collections.Generic;
using System.IO;
using ParquetSharpRust.IO;
using ParquetSharpRust.RowOriented;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestParquetRowWriter
{
    [Fact]
    public void CompletedMetadataIsIndependentOfRowWriterLifetime()
    {
        using var output = new MemoryStream();
        using var adapter = new OutputStream(output, leaveOpen: true);
        using var writer = ParquetFile.CreateRowWriter<ValueTuple<int>>(adapter, new[] { "id" });
        Assert.Null(writer.FileMetaData);
        writer.WriteRow(ValueTuple.Create(7));
        Assert.Null(writer.FileMetaData);
        writer.Close();
        using var metadata = writer.FileMetaData;
        Assert.NotNull(metadata);
        Assert.Equal(1, metadata.NumRows);
        Assert.Equal(1, metadata.NumRowGroups);
        writer.Dispose();
        Assert.Equal(1, metadata.NumRows);
        Assert.Throws<ObjectDisposedException>(() => writer.FileMetaData);
    }

    [Fact]
    public void TupleRowsRoundTripAcrossRowGroups()
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var writer = ParquetFile.CreateRowWriter<(int, string?, int?)>(
                path, new[] { "id", "name", "optional" }, Compression.Snappy,
                new Dictionary<string, string> { ["source"] = "row-api" }))
            {
                writer.WriteRowSpan(new (int, string?, int?)[]
                {
                    (1, "one", 10),
                    (2, null, null)
                });
                writer.WriteRow((3, "three", 30));
                writer.StartNewRowGroup();
                writer.WriteRows(new (int, string?, int?)[]
                {
                    (4, "four", null)
                });
                writer.Close();
                writer.Close();
            }

            using var reader = ParquetFile.CreateRowReader<(int, string?, int?)>(path);
            Assert.Equal(4, reader.FileMetaData.NumRows);
            Assert.Equal(2, reader.FileMetaData.NumRowGroups);
            Assert.Equal(new (int, string?, int?)[]
            {
                (1, "one", 10),
                (2, null, null),
                (3, "three", 30)
            }, reader.ReadRows(0));
            Assert.Equal(new (int, string?, int?)[]
            {
                (4, "four", null)
            }, reader.ReadRows(1));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TupleWriterSupportsSystemTupleRows()
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var writer = ParquetFile.CreateRowWriter<Tuple<int, string>>(
                path, new[] { "id", "name" }, Compression.Uncompressed))
            {
                writer.WriteRow(Tuple.Create(5, "five"));
            }

            using var reader = ParquetFile.CreateRowReader<Tuple<int, string>>(path);
            Assert.Equal(new[] { Tuple.Create(5, "five") }, reader.ReadRows(0));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void UnsupportedTupleArityIsRejectedBeforeCreatingOutput()
    {
        using var output = new MemoryStream();
        using var outputStream = new OutputStream(output, leaveOpen: true);
        Assert.Throws<NotSupportedException>(() =>
            ParquetFile.CreateRowWriter<(int, int, int, int, int, int, int, int)>(
                outputStream, new[] { "a", "b", "c", "d", "e", "f", "g", "h" }, Compression.Snappy));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void CustomLogicalTypeMappingsAreRejectedBeforeCreatingOutput()
    {
        using var output = new MemoryStream();
        using var outputStream = new OutputStream(output, leaveOpen: true);
        var logicalTypeFactory = new LogicalTypeFactory { DateAsDateOnly = true };
        Assert.Throws<NotSupportedException>(() =>
            ParquetFile.CreateRowWriter<ValueTuple<DateOnly>>(
                outputStream,
                new Column[] { new Column<DateOnly>("date") },
                logicalTypeFactory,
                new LogicalWriteConverterFactory(),
                Compression.Snappy));
        Assert.Equal(0, output.Length);
    }
}
