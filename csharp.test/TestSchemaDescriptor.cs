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
            typeof(int), typeof(uint?), typeof(long), typeof(ulong?), typeof(Half), typeof(Half?),
            typeof(float), typeof(double?),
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Float16IntervalAndNullSchemasMatchReferenceAndRoundTrip(bool encrypted)
    {
        using var halfNode = new Schema.PrimitiveNode("half", Repetition.Optional, LogicalType.Float16(), PhysicalType.FixedLenByteArray, 2);
        using var intervalNode = new Schema.PrimitiveNode("interval", Repetition.Optional, LogicalType.Interval(), PhysicalType.FixedLenByteArray, 12);
        using var nullNode = new Schema.PrimitiveNode("nil", Repetition.Optional, LogicalType.Null(), PhysicalType.Int32);
        using var root = new Schema.GroupNode("schema", Repetition.Required, new Schema.Node[] { halfNode, intervalNode, nullNode });

        using var refHalfNode = new ParquetSharp.Schema.PrimitiveNode("half", ParquetSharp.Repetition.Optional, ParquetSharp.LogicalType.Float16(), ParquetSharp.PhysicalType.FixedLenByteArray, 2);
        using var refIntervalNode = new ParquetSharp.Schema.PrimitiveNode("interval", ParquetSharp.Repetition.Optional, ParquetSharp.LogicalType.Interval(), ParquetSharp.PhysicalType.FixedLenByteArray, 12);
        using var refNullNode = new ParquetSharp.Schema.PrimitiveNode("nil", ParquetSharp.Repetition.Optional, ParquetSharp.LogicalType.Null(), ParquetSharp.PhysicalType.Int32);
        using var refRoot = new ParquetSharp.Schema.GroupNode("schema", ParquetSharp.Repetition.Required, new ParquetSharp.Schema.Node[] { refHalfNode, refIntervalNode, refNullNode });

        var key = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
        using var encryption = new FileEncryptionPropertiesBuilder(key).Build();
        using var writerPropsBuilder = new WriterPropertiesBuilder();
        if (encrypted) writerPropsBuilder.Encryption(encryption);
        using var writerProps = writerPropsBuilder.Build();

        using var refEncryption = new ParquetSharp.FileEncryptionPropertiesBuilder(key).Build();
        using var refPropsBuilder = new ParquetSharp.WriterPropertiesBuilder();
        if (encrypted) refPropsBuilder.Encryption(refEncryption);
        using var refProps = refPropsBuilder.Build();

        var intervalBytes = new byte[] { 1, 0, 0, 0, 2, 0, 0, 0, 3, 0, 0, 0 };
        using var stream = new MemoryStream();
        using var refStream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, root, writerProps, leaveOpen: true))
        using (var reference = new ParquetSharp.ParquetFileWriter(refStream, refRoot, refProps, leaveOpen: true))
        {
            for (var index = 0; index < 3; ++index)
            {
                AssertDescriptor(reference.ColumnDescriptor(index), writer.ColumnDescriptor(index));
                var actualTypes = writer.ColumnDescriptor(index).GetSystemTypes(LogicalTypeFactory.Default, null, false);
                if (index == 1)
                {
                    Assert.Equal(typeof(byte[]), actualTypes.Item3);
                    Assert.Throws<ArgumentOutOfRangeException>(() =>
                        reference.ColumnDescriptor(index).GetSystemTypes(ParquetSharp.LogicalTypeFactory.Default, null, false));
                }
                else
                {
                    var expectedTypes = reference.ColumnDescriptor(index).GetSystemTypes(ParquetSharp.LogicalTypeFactory.Default, null, false);
                    Assert.Equal(expectedTypes.Item3, actualTypes.Item3);
                }
            }
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<Half?>().WriteBatch(new Half?[] { (Half)(-1.5f), null, (Half)2.25f });
            group.NextColumn().LogicalWriter<byte[]?>().WriteBatch(new byte[]?[] { intervalBytes, null, new byte[12] });
            group.NextColumn().LogicalWriter<int?>().WriteBatch(new int?[] { null, null, null });
            writer.Close();
        }

        using var decryption = new FileDecryptionPropertiesBuilder().FooterKey(key).Build();
        using var readerProps = ReaderProperties.GetDefaultReaderProperties();
        if (encrypted) readerProps.FileDecryptionProperties = decryption;

        using var refDecryption = new ParquetSharp.FileDecryptionPropertiesBuilder().FooterKey(key).Build();
        using var refReaderProps = ParquetSharp.ReaderProperties.GetDefaultReaderProperties();
        if (encrypted) refReaderProps.FileDecryptionProperties = refDecryption;

        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()), readerProps);
        using var refReader = new ParquetSharp.ParquetFileReader(new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(stream.ToArray())), refReaderProps);
        for (var index = 0; index < 3; ++index)
            AssertDescriptor(refReader.FileMetaData.Schema.Column(index), reader.FileMetaData.Schema.Column(index), parsedMetadata: true);

        using var rowGroup = reader.RowGroup(0);
        Assert.Equal(new Half?[] { (Half)(-1.5f), null, (Half)2.25f }, rowGroup.Column(0).LogicalReader<Half?>().ReadAll(3));
        var readIntervals = rowGroup.Column(1).LogicalReader<byte[]?>().ReadAll(3);
        Assert.Equal(intervalBytes, readIntervals[0]);
        Assert.Null(readIntervals[1]);
        Assert.Equal(new byte[12], readIntervals[2]);
        Assert.Equal(new int?[] { null, null, null }, rowGroup.Column(2).LogicalReader<int?>().ReadAll(3));

        using var refRowGroup = refReader.RowGroup(0);
        Assert.Equal(new Half?[] { (Half)(-1.5f), null, (Half)2.25f }, refRowGroup.Column(0).LogicalReader<Half?>().ReadAll(3));
    }

    [Fact]
    public void SpanOverloadsForColumnGroupNodeColumnPathAndSortingColumnsWorkZeroAllocStyle()
    {
        using var path = new Schema.ColumnPath("root", "child", "leaf");
        Assert.Equal("root.child.leaf", path.ToDotString());
        Assert.Equal(new[] { "root", "child", "leaf" }, path.ToDotVector());

        using var schemaFromParams = Column.CreateSchemaNode(
            new Column<int>("id"),
            new Column<decimal>("amount", LogicalType.Decimal(18, 2)),
            new Column<Guid>("uuid"));
        Assert.Equal(3, schemaFromParams.FieldCount);
        Assert.Equal("schema", schemaFromParams.Name);

        ReadOnlySpan<Schema.Node> customNodes =
        [
            new Schema.PrimitiveNode("a", Repetition.Required, LogicalType.None(), PhysicalType.Int32),
            new Schema.PrimitiveNode("b", Repetition.Optional, LogicalType.String(), PhysicalType.ByteArray)
        ];
        using var groupFromSpan = new Schema.GroupNode("custom_group", Repetition.Required, customNodes);
        Assert.Equal(2, groupFromSpan.FieldCount);
        Assert.Equal("a", groupFromSpan.Field(0).Name);
        Assert.Equal("b", groupFromSpan.Field(1).Name);

        using var propsBuilder = new WriterPropertiesBuilder();
        propsBuilder.SortingColumns(
            new WriterProperties.SortingColumn(0, isDescending: false, nullsFirst: false),
            new WriterProperties.SortingColumn(1, isDescending: true, nullsFirst: true));
        using var props = propsBuilder.Build();
        Assert.Equal(2, props.SortingColumns().Length);

        ReadOnlySpan<Column> writerColumns =
        [
            new Column<int>("id"),
            new Column<decimal>("amount", LogicalType.Decimal(18, 2)),
            new Column<Guid>("uuid")
        ];
        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, writerColumns, null, props, leaveOpen: true))
        {
            using var rowGroup = writer.AppendRowGroup();
            rowGroup.NextColumn().LogicalWriter<int>().WriteBatch([1, 2]);
            rowGroup.NextColumn().LogicalWriter<decimal>().WriteBatch([12.34m, -56.78m]);
            rowGroup.NextColumn().LogicalWriter<Guid>().WriteBatch([Guid.Empty, Guid.Parse("00112233-4455-6677-8899-aabbccddeeff")]);
            writer.Close();
        }

        stream.Position = 0;
        using var arrowReader = new Arrow.FileReader(stream, leaveOpen: true);
        ReadOnlySpan<int> selectedGroups = [0];
        ReadOnlySpan<int> selectedColumns = [0, 2];
        using var batchStream = arrowReader.GetRecordBatchReader(selectedGroups, selectedColumns);
        Assert.Equal(2, batchStream.Schema.FieldsList.Count);
        Assert.Equal("id", batchStream.Schema.GetFieldByIndex(0).Name);
        Assert.Equal("uuid", batchStream.Schema.GetFieldByIndex(1).Name);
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
        using var expectedLogical = expected.LogicalType;
        using var actualLogical = actual.LogicalType;
        if (parsedMetadata && expectedLogical is ParquetSharp.IntervalLogicalType)
        {
            // ParquetSharp also reads absent precision/scale on legacy ConvertedType-only fields as 0.
            Assert.Equal(0, expected.TypePrecision);
            Assert.Equal(-1, actual.TypePrecision);
            Assert.Equal(0, expected.TypeScale);
            Assert.Equal(-1, actual.TypeScale);
        }
        else
        {
            Assert.Equal(expected.TypePrecision, actual.TypePrecision);
            Assert.Equal(expected.TypeScale, actual.TypeScale);
        }
        using var expectedPath = expected.Path;
        using var actualPath = actual.Path;
        Assert.Equal(expectedPath.ToDotVector(), actualPath.ToDotVector());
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
