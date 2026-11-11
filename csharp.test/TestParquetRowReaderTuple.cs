using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ParquetSharpRust.RowOriented;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestParquetRowReaderTuple
{
    [Fact]
    public void ReadsNullableRowsAcrossRowGroupsInSchemaOrder()
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[]
               {
                   new Column<int>("id"), new Column<string>("label"), new Column<double?>("value")
               }, leaveOpen: true))
        {
            using (var group = writer.AppendRowGroup())
            {
                group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 4, 7 });
                group.NextColumn().LogicalWriter<string?>().WriteBatch(new string?[] { "alpha", null });
                group.NextColumn().LogicalWriter<double?>().WriteBatch(new double?[] { null, 2.5 });
            }
            using (var group = writer.AppendRowGroup())
            {
                group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 9 });
                group.NextColumn().LogicalWriter<string?>().WriteBatch(new string?[] { "last" });
                group.NextColumn().LogicalWriter<double?>().WriteBatch(new double?[] { -8.5 });
            }
            writer.Close();
        }

        using var file = new ParquetFileReader(new MemoryStream(output.ToArray()));
        using var reader = new ParquetRowReader<(int, string?, double?)>(file, leaveOpen: true);
        var expected = new (int, string?, double?)[] { (4, "alpha", null), (7, null, 2.5), (9, "last", -8.5) };
        Assert.Same(file, reader.FileReader);
        Assert.Equal(2, reader.FileMetaData.NumRowGroups);
        Assert.Equal(3, reader.FileMetaData.NumRows);
        Assert.Equal(expected[..2], reader.ReadRows(0));
        Assert.Equal(expected[2..], reader.ReadRows(1));
        Assert.Equal(expected, reader.ReadRows());
        Assert.Equal(expected[..2], reader.ReadRows(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.ReadRows(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.ReadRows(2));

        using var reference = new ParquetRowReader<Tuple<int, string?, double?>>(file, leaveOpen: true);
        Assert.Equal(expected.Select(row => Tuple.Create(row.Item1, row.Item2, row.Item3)), reference.ReadRows());
    }

    [Theory]
    [MemberData(nameof(TupleShapes))]
    public void SupportsTupleAndValueTupleAritiesOneThroughSeven(object expected)
    {
        var arity = expected.GetType().GetGenericArguments().Length;
        using var output = new MemoryStream();
        var columns = Enumerable.Range(1, arity).Select(index => (Column)new Column<int>("c" + index)).ToArray();
        using (var writer = new ParquetFileWriter(output, columns, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            for (var index = 1; index <= arity; ++index)
                group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { index });
            writer.Close();
        }
        using var file = new ParquetFileReader(new MemoryStream(output.ToArray()));
        var actual = typeof(TestParquetRowReaderTuple)
            .GetMethod(nameof(ReadFirstRow), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(expected.GetType())
            .Invoke(null, new object[] { file });
        Assert.Equal(expected, actual);
    }

    public static IEnumerable<object[]> TupleShapes()
    {
        yield return new object[] { new ValueTuple<int>(1) };
        yield return new object[] { (1, 2) };
        yield return new object[] { (1, 2, 3) };
        yield return new object[] { (1, 2, 3, 4) };
        yield return new object[] { (1, 2, 3, 4, 5) };
        yield return new object[] { (1, 2, 3, 4, 5, 6) };
        yield return new object[] { (1, 2, 3, 4, 5, 6, 7) };
        yield return new object[] { Tuple.Create(1) };
        yield return new object[] { Tuple.Create(1, 2) };
        yield return new object[] { Tuple.Create(1, 2, 3) };
        yield return new object[] { Tuple.Create(1, 2, 3, 4) };
        yield return new object[] { Tuple.Create(1, 2, 3, 4, 5) };
        yield return new object[] { Tuple.Create(1, 2, 3, 4, 5, 6) };
        yield return new object[] { Tuple.Create(1, 2, 3, 4, 5, 6, 7) };
    }

    [Fact]
    public void RoundTripsSupportedScalarLogicalTypes()
    {
        RoundTrip(new[] { false, true });
        RoundTrip(new[] { sbyte.MinValue, sbyte.MaxValue });
        RoundTrip(new[] { byte.MinValue, byte.MaxValue });
        RoundTrip(new[] { short.MinValue, short.MaxValue });
        RoundTrip(new[] { ushort.MinValue, ushort.MaxValue });
        RoundTrip(new[] { int.MinValue, int.MaxValue });
        RoundTrip(new[] { uint.MinValue, uint.MaxValue });
        RoundTrip(new[] { long.MinValue, long.MaxValue });
        RoundTrip(new[] { ulong.MinValue, ulong.MaxValue });
        RoundTrip(new[] { (Half)(-1.25f), (Half)2.5f });
        RoundTrip(new[] { -1.25f, 2.5f });
        RoundTrip(new[] { -1.25, 2.5 });
        RoundTrip(new[] { -123.45m, 6.78m }, LogicalType.Decimal(12, 2));
        RoundTrip(new string?[] { "héllo", null, "" });
        RoundTrip(new byte[]?[] { new byte[] { 0, 1, 255 }, null, Array.Empty<byte>() });
        RoundTrip(new[] { Guid.Empty, Guid.Parse("d4f2ab31-6534-4e99-8b19-4c142672e50a") });
        RoundTrip(new[] { DateTime.UnixEpoch.AddTicks(-1230), DateTime.UnixEpoch.AddTicks(4560) });
        RoundTrip(new[] { new DateOnly(1960, 1, 1), new DateOnly(2024, 2, 3) });
        RoundTrip(new[] { TimeSpan.Zero, TimeSpan.FromHours(12) });
        RoundTrip(new[] { TimeOnly.MinValue, new TimeOnly(12, 34, 56) });
    }

    [Fact]
    public void RoundTripsNullableScalarLogicalTypes()
    {
        RoundTrip(new bool?[] { true, null });
        RoundTrip(new sbyte?[] { -12, null });
        RoundTrip(new byte?[] { 255, null });
        RoundTrip(new short?[] { -1234, null });
        RoundTrip(new ushort?[] { 1234, null });
        RoundTrip(new int?[] { -123, null });
        RoundTrip(new uint?[] { uint.MaxValue, null });
        RoundTrip(new long?[] { long.MinValue, null });
        RoundTrip(new ulong?[] { ulong.MaxValue, null });
        RoundTrip(new Half?[] { (Half)1.25f, null });
        RoundTrip(new float?[] { 1.25f, null });
        RoundTrip(new double?[] { 2.5, null });
        RoundTrip(new decimal?[] { 12.34m, null }, LogicalType.Decimal(12, 2));
        RoundTrip(new Guid?[] { Guid.Empty, null });
        RoundTrip(new DateTime?[] { DateTime.UnixEpoch, null });
        RoundTrip(new DateOnly?[] { new DateOnly(2024, 2, 3), null });
        RoundTrip(new TimeSpan?[] { TimeSpan.FromMinutes(1), null });
        RoundTrip(new TimeOnly?[] { new TimeOnly(1, 2, 3), null });
        RoundTrip(new int?[] { null, null });
    }

    [Fact]
    public void ReadsEmptyFilesAndEmptyRowGroups()
    {
        foreach (var appendGroup in new[] { false, true })
        {
            using var output = new MemoryStream();
            using (var writer = new ParquetFileWriter(output, new Column[] { new Column<int>("id") }, leaveOpen: true))
            {
                if (appendGroup)
                {
                    using var group = writer.AppendRowGroup();
                    group.NextColumn().LogicalWriter<int>().WriteBatch(Array.Empty<int>());
                }
                writer.Close();
            }
            using var file = new ParquetFileReader(new MemoryStream(output.ToArray()));
            using var reader = new ParquetRowReader<ValueTuple<int>>(file, leaveOpen: true);
            Assert.Empty(reader.ReadRows());
            if (file.FileMetaData.NumRowGroups != 0) Assert.Empty(reader.ReadRows(0));
        }
    }

    [Fact]
    public void RejectsUnsupportedShapesAndFieldTypes()
    {
        using var file = CreateSingleIntFile();
        Assert.Contains("arity 1 through 7", Assert.Throws<NotSupportedException>(
            () => new ParquetRowReader<int>(file, leaveOpen: true)).Message);
        Assert.Throws<NotSupportedException>(() => new ParquetRowReader<ValueTuple>(file, leaveOpen: true));
        Assert.Throws<NotSupportedException>(() => new ParquetRowReader<(int, int, int, int, int, int, int, int)>(file, leaveOpen: true));
        Assert.Throws<NotSupportedException>(() => new ParquetRowReader<Tuple<int, int, int, int, int, int, int, Tuple<int>>>(file, leaveOpen: true));
        Assert.Throws<NotSupportedException>(() => new ParquetRowReader<ValueTuple<object>>(file, leaveOpen: true));
        Assert.Throws<NotSupportedException>(() => new ParquetRowReader<ValueTuple<int[]>>(file, leaveOpen: true));
        Assert.Throws<NotSupportedException>(() => new ParquetRowReader<ValueTuple<(int, int)>>(file, leaveOpen: true));
        Assert.Throws<NotSupportedException>(() => new ParquetRowReader<ValueTuple<DayOfWeek>>(file, leaveOpen: true));
        Assert.Throws<NotSupportedException>(() => new ParquetRowReader<ValueTuple<DateTimeOffset>>(file, leaveOpen: true));
        Assert.Throws<NotSupportedException>(() => new ParquetRowReader<ValueTuple<char>>(file, leaveOpen: true));
        Assert.Contains("columns", Assert.Throws<NotSupportedException>(
            () => new ParquetRowReader<(int, int)>(file, leaveOpen: true)).Message);
        Assert.Contains("Column 'id'", Assert.Throws<NotSupportedException>(
            () => new ParquetRowReader<ValueTuple<string>>(file, leaveOpen: true)).Message);
        Assert.Equal(1, file.FileMetaData.NumRows);
    }

    [Fact]
    public void DisposesOwnedReaderAndCanLeaveBorrowedReaderOpen()
    {
        Assert.Throws<ArgumentNullException>(() => new ParquetRowReader<ValueTuple<int>>(null!, leaveOpen: true));
        using var file = CreateSingleIntFile();
        var borrowed = new ParquetRowReader<ValueTuple<int>>(file, leaveOpen: true);
        borrowed.Dispose();
        borrowed.Dispose();
        Assert.Equal(1, file.FileMetaData.NumRows);
        Assert.Throws<ObjectDisposedException>(() => borrowed.ReadRows());
        Assert.Throws<ObjectDisposedException>(() => borrowed.ReadRows(0));
        Assert.Throws<ObjectDisposedException>(() => borrowed.FileReader);
        Assert.Throws<ObjectDisposedException>(() => borrowed.FileMetaData);

        var owned = new ParquetRowReader<ValueTuple<int>>(file, leaveOpen: false);
        owned.Close();
        owned.Dispose();
        Assert.Throws<ObjectDisposedException>(() => file.FileMetaData);
        Assert.Throws<ObjectDisposedException>(() => owned.ReadRows());
    }

    [Fact]
    public void ReportsNullInNonNullableField()
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[] { new Column<int?>("id") }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int?>().WriteBatch(new int?[] { null });
            writer.Close();
        }
        using var file = new ParquetFileReader(new MemoryStream(output.ToArray()));
        using var reader = new ParquetRowReader<ValueTuple<int>>(file, leaveOpen: true);
        Assert.Contains("null", Assert.Throws<ParquetException>(() => reader.ReadRows()).Message);
    }

    private static object ReadFirstRow<TTuple>(ParquetFileReader file)
    {
        using var reader = new ParquetRowReader<TTuple>(file, leaveOpen: true);
        return Assert.Single(reader.ReadRows())!;
    }

    private static void RoundTrip<T>(T[] values, LogicalType? logicalType = null)
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(
                   output, new Column[] { new Column<T>("value", logicalType) }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<T>().WriteBatch(values);
            writer.Close();
        }
        using var file = new ParquetFileReader(new MemoryStream(output.ToArray()));
        using var reader = new ParquetRowReader<ValueTuple<T>>(file, leaveOpen: true);
        var rows = reader.ReadRows();
        Assert.Equal(values.Length, rows.Length);
        for (var index = 0; index < values.Length; ++index)
            Assert.Equal(values[index], rows[index].Item1);
    }

    private static ParquetFileReader CreateSingleIntFile()
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[] { new Column<int>("id") }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 42 });
            writer.Close();
        }
        return new ParquetFileReader(new MemoryStream(output.ToArray()));
    }
}
