using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ParquetSharpRust.SmokeTest;

internal static class Program
{
    private static int Main()
    {
        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, new Column[] { new Column<int>("value") }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            using var column = group.NextColumn().LogicalWriter<int>();
            column.WriteBatch(new[] { 1, 2, 3 });
            writer.Close();
        }
        var bytes = stream.ToArray();
        if (bytes.Length < 8 || !bytes.AsSpan(0, 4).SequenceEqual("PAR1"u8)
            || !bytes.AsSpan(bytes.Length - 4).SequenceEqual("PAR1"u8))
        {
            throw new InvalidOperationException("The native writer did not produce a complete Parquet file.");
        }
        stream.Position = 0;
        using (var reader = new ParquetFileReader(stream, leaveOpen: true))
        {
            using var rowGroup = reader.RowGroup(0);
            using var columnReader = rowGroup.Column(0).LogicalReader<int>();
            var values = columnReader.ReadAll(3);
            if (!values.AsSpan().SequenceEqual([1, 2, 3]))
            {
                throw new InvalidOperationException("The native reader did not round-trip the expected values.");
            }
        }
        stream.Position = 0;
        var summary = ParquetInspector.Inspect(stream, leaveOpen: true);
        if (summary.NumRows != 3 || summary.NumColumns != 1)
        {
            throw new InvalidOperationException("ParquetInspector did not return the expected file summary.");
        }
        Console.WriteLine($"Native writer produced a {bytes.Length}-byte Parquet file ({RuntimeInformation.FrameworkDescription}, {RuntimeInformation.ProcessArchitecture}).");
        return 0;
    }
}
