using System;
using System.IO;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestSchemaDescriptor
{
    [Fact]
    public void FlatDescriptorsMatchReferenceAndEmittedSchema()
    {
        var types = new[] {
            typeof(bool), typeof(bool?), typeof(sbyte), typeof(byte?), typeof(short), typeof(ushort?),
            typeof(int), typeof(uint?), typeof(long), typeof(ulong?), typeof(float), typeof(double?),
            typeof(string), typeof(byte[]), typeof(Guid), typeof(Guid?), typeof(DateTime),
            typeof(DateTime?), typeof(TimeSpan), typeof(TimeSpan?), typeof(DateOnly), typeof(DateOnly?),
            typeof(TimeOnly), typeof(TimeOnly?)
        };
        var columns = new Column[types.Length + 5];
        var referenceColumns = new ParquetSharp.Column[columns.Length];
        for (var index = 0; index < types.Length; ++index)
        {
            var name = index == 12 ? "literal.dot.\u00e9" : "value" + index;
            columns[index] = new Column(types[index], name);
            referenceColumns[index] = new ParquetSharp.Column(types[index], name);
        }
        columns[types.Length] = new Column<decimal>("small", LogicalType.Decimal(4, 2));
        referenceColumns[types.Length] = new ParquetSharp.Column<decimal>("small", ParquetSharp.LogicalType.Decimal(4, 2));
        columns[types.Length + 1] = new Column<decimal?>("large", LogicalType.Decimal(29, 3));
        referenceColumns[types.Length + 1] = new ParquetSharp.Column<decimal?>("large", ParquetSharp.LogicalType.Decimal(29, 3));
        columns[types.Length + 2] = new Column<DateTime>("millis", LogicalType.Timestamp(false, TimeUnit.Millis));
        referenceColumns[types.Length + 2] = new ParquetSharp.Column<DateTime>("millis", ParquetSharp.LogicalType.Timestamp(false, ParquetSharp.TimeUnit.Millis));
        columns[types.Length + 3] = new Column<TimeOnly?>("timeMillis", LogicalType.Time(false, TimeUnit.Millis));
        referenceColumns[types.Length + 3] = new ParquetSharp.Column<TimeOnly?>("timeMillis", ParquetSharp.LogicalType.Time(false, ParquetSharp.TimeUnit.Millis));
        columns[types.Length + 4] = new Column(typeof(decimal), "explicitWidth", LogicalType.Decimal(18, 0), length: 16, fieldId: 42);
        referenceColumns[types.Length + 4] = new ParquetSharp.Column(typeof(decimal), "explicitWidth", ParquetSharp.LogicalType.Decimal(18, 0), length: 16, fieldId: 42);
        using var stream = new MemoryStream();
        using var referenceStream = new MemoryStream();
        using var writer = new ParquetFileWriter(stream, columns, leaveOpen: true);
        using var reference = new ParquetSharp.ParquetFileWriter(referenceStream, referenceColumns);
        Assert.Equal(reference.Schema.Name, writer.Schema.Name);
        Assert.Equal(reference.Schema.NumColumns, writer.Schema.NumColumns);
        var schema = writer.Schema;
        for (var index = 0; index < columns.Length; ++index)
        {
            AssertDescriptor(reference.ColumnDescriptor(index), writer.ColumnDescriptor(index));
            Assert.Same(schema.Column(index), writer.ColumnDescriptor(index));
            Assert.Equal(reference.Schema.ColumnIndex(columns[index].Name), schema.ColumnIndex(columns[index].Name));
        }
        Assert.Equal(-1, schema.ColumnIndex("missing"));
        Assert.Equal(-1, schema.ColumnIndex("VALUE0"));
        Assert.Equal(-1, schema.ColumnIndex(""));
        Assert.Throws<ArgumentNullException>(() => schema.ColumnIndex((string)null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => schema.Column(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.ColumnDescriptor(columns.Length));
        writer.Close();
        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(stream.ToArray()));
        using var reader = new ParquetSharp.ParquetFileReader(input);
        Assert.Equal(reader.FileMetaData.Schema.Name, schema.Name);
        for (var index = 0; index < columns.Length; ++index)
            AssertDescriptor(reader.FileMetaData.Schema.Column(index), schema.Column(index), parsedMetadata: true);
        writer.Dispose();
        // Descriptors are owned managed snapshots, not borrowed native pointers.
        Assert.Equal(columns.Length, schema.NumColumns);
        Assert.Equal("literal.dot.\u00e9", schema.Column(12).Name);
        Assert.Throws<ObjectDisposedException>(() => writer.Schema);
    }

    [Fact]
    public void ColumnAccessAndNoneOverridesDescribeActualOutput()
    {
        using var stream = new MemoryStream();
        using var file = new ParquetFileWriter(stream, new Column[] {
            new Column<int>("id", LogicalType.None()), new Column<string>("literal.dot", LogicalType.None())
        }, leaveOpen: true);
        var schema = file.Schema;
        using var path = schema.Column(1).Path;
        Assert.Equal(new[] { "literal.dot" }, path.ToDotVector());
        path.Dispose();
        using var anotherPath = schema.Column(1).Path;
        Assert.Equal("literal.dot", anotherPath.ToDotString());
        using var group = file.AppendRowGroup();
        using var id = group.NextColumn();
        AssertDescriptorSame(schema.Column(0), id.ColumnDescriptor);
        id.LogicalWriter<int>().WriteBatch(new[] { 1, 2 });
        using var text = group.NextColumn();
        AssertDescriptorSame(schema.Column(1), text.ColumnDescriptor);
        text.LogicalWriter<string?>().WriteBatch(new string?[] { "hello", null });
        file.Close();
        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(stream.ToArray()));
        using var reader = new ParquetSharp.ParquetFileReader(input);
        for (var index = 0; index < 2; ++index)
        {
            Assert.IsType<NoneLogicalType>(schema.Column(index).LogicalType);
            AssertDescriptor(reader.FileMetaData.Schema.Column(index), schema.Column(index), parsedMetadata: true);
        }
    }

    private static void AssertDescriptorSame(ColumnDescriptor expected, ColumnDescriptor actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.PhysicalType, actual.PhysicalType);
        Assert.Equal(expected.MaxDefinitionLevel, actual.MaxDefinitionLevel);
        Assert.Equal(expected.MaxRepetitionLevel, actual.MaxRepetitionLevel);
        Assert.Equal(expected.TypeLength, actual.TypeLength);
    }

    private static void AssertDescriptor(ParquetSharp.ColumnDescriptor expected, ColumnDescriptor actual, bool parsedMetadata = false)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal((int)expected.PhysicalType, (int)actual.PhysicalType);
        Assert.Equal((int)expected.SortOrder, (int)actual.SortOrder);
        Assert.Equal(expected.MaxDefinitionLevel, actual.MaxDefinitionLevel);
        Assert.Equal(expected.MaxRepetitionLevel, actual.MaxRepetitionLevel);
        if (parsedMetadata && expected.PhysicalType != ParquetSharp.PhysicalType.FixedLenByteArray)
        {
            // ParquetSharp also reads absent type_length as 0 but reports -1 on live writer schemas.
            Assert.Equal(0, expected.TypeLength);
            Assert.Equal(-1, actual.TypeLength);
        }
        else Assert.Equal(expected.TypeLength, actual.TypeLength);
        Assert.Equal(expected.TypePrecision, actual.TypePrecision);
        Assert.Equal(expected.TypeScale, actual.TypeScale);
        using var expectedPath = expected.Path;
        using var actualPath = actual.Path;
        Assert.Equal(expectedPath.ToDotVector(), actualPath.ToDotVector());
        using var expectedLogical = expected.LogicalType;
        using var actualLogical = actual.LogicalType;
        Assert.Equal(expectedLogical.GetType().Name, actualLogical.GetType().Name);
        if (expectedLogical is ParquetSharp.IntLogicalType integer)
        {
            var ours = Assert.IsType<IntLogicalType>(actualLogical);
            Assert.Equal(integer.BitWidth, ours.BitWidth);
            Assert.Equal(integer.IsSigned, ours.IsSigned);
        }
        if (expectedLogical is ParquetSharp.DecimalLogicalType number)
        {
            var ours = Assert.IsType<DecimalLogicalType>(actualLogical);
            Assert.Equal(number.Precision, ours.Precision);
            Assert.Equal(number.Scale, ours.Scale);
        }
        if (expectedLogical is ParquetSharp.TimestampLogicalType timestamp)
        {
            var ours = Assert.IsType<TimestampLogicalType>(actualLogical);
            Assert.Equal(timestamp.IsAdjustedToUtc, ours.IsAdjustedToUtc);
            Assert.Equal((int)timestamp.TimeUnit, (int)ours.TimeUnit);
        }
        if (expectedLogical is ParquetSharp.TimeLogicalType time)
        {
            var ours = Assert.IsType<TimeLogicalType>(actualLogical);
            Assert.Equal(time.IsAdjustedToUtc, ours.IsAdjustedToUtc);
            Assert.Equal((int)time.TimeUnit, (int)ours.TimeUnit);
        }
    }
}
