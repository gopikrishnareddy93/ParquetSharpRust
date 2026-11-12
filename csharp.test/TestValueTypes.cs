using System;
using Xunit;
using ParquetSharpRust.Schema;

namespace ParquetSharpRust.Test;

public sealed class TestValueTypes
{
    [Fact]
    public void DateStoresDaysFromUnixEpochAndPreservesDateOnlyArithmetic()
    {
        var date = new Date(1970, 1, 1);
        Assert.Equal(0, date.Days);
        Assert.Equal(DateTime.UnixEpoch, date.DateTime);
        Assert.Equal(-1, new Date(new DateTime(1969, 12, 31)).Days);
        Assert.Equal(new Date(2024, 3, 15), date.AddDays(new Date(2024, 3, 15).Days));
        Assert.True(date < new Date(1));
        Assert.Equal("1970-01-01", date.ToString());
        Assert.Throws<ArgumentOutOfRangeException>(() => new Date(2024, 13, 1));
    }

    [Fact]
    public void NanosecondWrappersUseCheckedNanosecondValues()
    {
        var beforeEpoch = DateTime.UnixEpoch.AddTicks(-1);
        Assert.Equal(-100, new DateTimeNanos(beforeEpoch).Ticks);
        Assert.Equal(beforeEpoch, new DateTimeNanos(-100).DateTime);
        Assert.Equal(-100, DateTimeNanos.FromDotnetTicks(beforeEpoch.Ticks).Ticks);
        Assert.Equal(DateTimeNanos.FromDotnetTicks(beforeEpoch.Ticks), new DateTimeNanos(beforeEpoch));
        Assert.True(new DateTimeNanos(-101) < new DateTimeNanos(-100));
        Assert.Equal(new DateTime(1677, 9, 21, 0, 12, 43, DateTimeKind.Unspecified).AddTicks(1452242),
            DateTimeNanos.MinDateTimeValue);
        Assert.Equal(new DateTime(2262, 4, 11, 23, 47, 16, DateTimeKind.Unspecified).AddTicks(8547758),
            DateTimeNanos.MaxDateTimeValue);
        Assert.Throws<OverflowException>(() => new DateTimeNanos(DateTime.MinValue));

        Assert.Equal(300, new TimeSpanNanos(TimeSpan.FromTicks(3)).Ticks);
        Assert.Equal(TimeSpan.FromTicks(-1), new TimeSpanNanos(-199).TimeSpan);
        Assert.True(new TimeSpanNanos(-1).Equals(new TimeSpanNanos(-1)));
    }

    [Fact]
    public void Int96PreservesWordsAndValueEquality()
    {
        var value = new Int96(unchecked((int)0x89abcdef), 0x12345678, -1);
        Assert.Equal(unchecked((int)0x89abcdef), value.A);
        Assert.Equal(0x12345678, value.B);
        Assert.Equal(-1, value.C);
        Assert.Equal(value, new Int96(value.A, value.B, value.C));
        Assert.NotEqual(value, new Int96(value.A, value.B, 0));
    }

    [Fact]
    public void SchemaTreeNodesCloneAndResolveFlatColumnRoots()
    {
        var primitive = new PrimitiveNode("count", Repetition.Required, LogicalType.Int(32, true), PhysicalType.Int32, 0, 7);
        var optional = new PrimitiveNode("payload", Repetition.Optional, LogicalType.String(), PhysicalType.ByteArray, 0);
        var root = new GroupNode("root", Repetition.Required, new Node[] { primitive, optional }, LogicalType.None(), 5);
        Assert.Equal(NodeType.Group, root.NodeType);
        Assert.Equal(NodeType.Primitive, primitive.NodeType);
        Assert.Equal(2, root.FieldCount);
        Assert.Equal(1, root.FieldIndex("payload"));
        Assert.Equal(-1, root.FieldIndex("missing"));
        Assert.Same(primitive, root.Field(0));
        Assert.Equal(new[] { "count" }, primitive.Path.ToDotVector());
        Assert.Equal(7, primitive.FieldId);
        Assert.Equal(-1, primitive.TypeLength);
        Assert.True(root.Equals(root.DeepClone()));
        Assert.NotSame(root, root.DeepClone());
        Assert.Throws<ArgumentException>(() => new GroupNode("duplicate", Repetition.Required,
            new Node[] { new PrimitiveNode("x", Repetition.Required, LogicalType.None(), PhysicalType.Int32, 0),
                new PrimitiveNode("x", Repetition.Required, LogicalType.None(), PhysicalType.Int32, 0) }, LogicalType.None()));
    }

    [Fact]
    public void ReferenceValueTypesAndEnumsMatch()
    {
        var options = new CacheOptions(100, 200, true, 4);
        var referenceOptions = new ParquetSharp.CacheOptions(100, 200, true, 4);
        Assert.Equal(referenceOptions.hole_size_limit, options.hole_size_limit);
        Assert.Equal(referenceOptions.range_size_limit, options.range_size_limit);
        Assert.Equal(referenceOptions.lazy, options.lazy);
        Assert.Equal(referenceOptions.prefetch_limit, options.prefetch_limit);

        Assert.Equal("payload", new Nested<string>("payload").Value);
        Assert.Equal(Enum.GetNames<ParquetSharp.Compression>(), Enum.GetNames<Compression>());
        Assert.Equal(Enum.GetNames<ParquetSharp.TimeUnit>(), Enum.GetNames<TimeUnit>());
        Assert.Equal(Enum.GetNames<ParquetSharp.ParquetCipher>(), Enum.GetNames<ParquetCipher>());
        Assert.Equal(Enum.GetNames<ParquetSharp.SizeStatisticsLevel>(), Enum.GetNames<SizeStatisticsLevel>());
        foreach (var name in Enum.GetNames<Compression>())
            Assert.Equal((int)Enum.Parse<ParquetSharp.Compression>(name), (int)Enum.Parse<Compression>(name));
        foreach (var name in Enum.GetNames<TimeUnit>())
            Assert.Equal((int)Enum.Parse<ParquetSharp.TimeUnit>(name), (int)Enum.Parse<TimeUnit>(name));
        foreach (var name in Enum.GetNames<ParquetCipher>())
            Assert.Equal((int)Enum.Parse<ParquetSharp.ParquetCipher>(name), (int)Enum.Parse<ParquetCipher>(name));
        foreach (var name in Enum.GetNames<SizeStatisticsLevel>())
            Assert.Equal((int)Enum.Parse<ParquetSharp.SizeStatisticsLevel>(name), (int)Enum.Parse<SizeStatisticsLevel>(name));

        var referenceException = new ParquetSharp.ParquetException("Type", "message");
        var actualException = new ParquetException("Type", "message");
        Assert.Equal(referenceException.Message, actualException.Message);
    }

    [Fact]
    public void ColumnSchemaNodeFactoriesAndNodePathsMatchReference()
    {
        var columns = new Column[]
        {
            new Column<int>("id", fieldId: 7),
            new Column<string?>("text"),
            new Column<decimal>("amount", LogicalType.Decimal(18, 2))
        };
        var referenceColumns = new ParquetSharp.Column[]
        {
            new ParquetSharp.Column<int>("id", null, fieldId: 7),
            new ParquetSharp.Column<string?>("text", null),
            new ParquetSharp.Column<decimal>("amount", ParquetSharp.LogicalType.Decimal(18, 2))
        };

        using var actualId = columns[0].CreateSchemaNode();
        using var expectedId = referenceColumns[0].CreateSchemaNode();
        using var actualIdWithFactory = columns[0].CreateSchemaNode(LogicalTypeFactory.Default);
        Assert.Equal(expectedId.Name, actualId.Name);
        Assert.Equal((int)expectedId.Repetition, (int)actualId.Repetition);
        Assert.Equal(expectedId.FieldId, actualId.FieldId);
        Assert.Equal((int)Assert.IsType<ParquetSharp.Schema.PrimitiveNode>(expectedId).PhysicalType,
            (int)Assert.IsType<PrimitiveNode>(actualId).PhysicalType);
        Assert.Equal(actualId.Name, actualIdWithFactory.Name);

        using var actualRoot = Column.CreateSchemaNode(columns, "schema");
        using var actualRootWithFactory = Column.CreateSchemaNode(columns, LogicalTypeFactory.Default, "schema");
        using var expectedRoot = ParquetSharp.Column.CreateSchemaNode(referenceColumns, "schema");
        using var expectedRootWithFactory = ParquetSharp.Column.CreateSchemaNode(
            referenceColumns, ParquetSharp.LogicalTypeFactory.Default, "schema");
        Assert.Equal(expectedRoot.Name, actualRoot.Name);
        Assert.Equal(expectedRoot.FieldCount, actualRoot.FieldCount);
        Assert.Equal(expectedRootWithFactory.FieldCount, actualRootWithFactory.FieldCount);
        Assert.Equal(actualRoot.Name, actualRootWithFactory.Name);
        for (var index = 0; index < actualRoot.FieldCount; ++index)
            Assert.Equal(expectedRoot.Field(index).Name, actualRoot.Field(index).Name);

        using var path = new ColumnPath(actualRoot.Field(0));
        using var expectedPath = expectedRoot.Field(0).Path;
        Assert.Equal(expectedPath.ToDotVector(), path.ToDotVector());
        Assert.Throws<ArgumentNullException>(() => new ColumnPath((Node)null!));
    }

    [Fact]
    public void FlatSchemaDescriptorExposesRootNodesAndConvertedTypes()
    {
        var columns = new Column[]
        {
            new Column<int>("id", fieldId: 4),
            new Column<string?>("name")
        };
        using var stream = new System.IO.MemoryStream();
        using var writer = new ParquetFileWriter(stream, columns, leaveOpen: true);
        var schema = writer.Schema;
        Assert.Equal(NodeType.Group, schema.SchemaRoot.NodeType);
        Assert.Same(schema.GroupNode, schema.SchemaRoot);
        Assert.Equal(2, schema.GroupNode.FieldCount);
        Assert.Equal(0, schema.ColumnIndex(schema.ColumnRoot(0)));
        Assert.Equal(-1, schema.ColumnIndex(new PrimitiveNode("absent", Repetition.Required, LogicalType.None(), PhysicalType.Int32, 0)));
        var id = Assert.IsType<PrimitiveNode>(schema.ColumnRoot(0));
        Assert.Equal(4, id.FieldId);
        Assert.Equal(ConvertedType.Int32, id.LogicalType is IntLogicalType ? ConvertedType.Int32 : ConvertedType.None);
        Assert.Equal(ConvertedType.UTF8, ToConvertedType(schema.ColumnRoot(1).LogicalType));
        Assert.Equal(ColumnOrder.TypeDefinedOrder, schema.Column(0).ColumnOrder);
    }

    [Fact]
    public void LogicalTypeFactoryAndSchemaConvertedTypesCoverCommonAnnotations()
    {
        Assert.True(LogicalTypeFactory.Default.IsSupported(typeof(int)));
        using var stream = new System.IO.MemoryStream();
        using var writer = new ParquetFileWriter(stream, new Column[] { new Column<string>("text") }, leaveOpen: true);
        Assert.Same(LogicalTypeFactory.Default, writer.LogicalTypeFactory);
        Assert.Same(LogicalWriteConverterFactory.Default, writer.LogicalWriteConverterFactory);
        Assert.Equal(typeof(string), LogicalTypeFactory.Default.GetSystemTypes(
            writer.Schema.Column(0)).Item1);
        Assert.Equal(typeof(string), writer.Schema.Column(0)
            .GetSystemTypes(LogicalTypeFactory.Default, null, useNesting: true).Item3);
        Assert.Equal("Byte[]/String/String",
            writer.Schema.Column(0).Apply(LogicalTypeFactory.Default, new DescriptorTypeVisitor()));
        using (var rowGroup = writer.AppendRowGroup())
        using (var columnWriter = rowGroup.NextColumn())
        using (var logicalWriter = columnWriter.LogicalWriterOverride<byte[]>())
            Assert.IsType<LogicalColumnWriter<byte[]>>(logicalWriter);

        Assert.Equal(ConvertedType.TimestampMillis,
            new PrimitiveNode("timestamp", Repetition.Required,
                LogicalType.Timestamp(true, TimeUnit.Millis), PhysicalType.Int64, 0).ConvertedType);
        Assert.Equal(ConvertedType.Interval, new GroupNode("interval", Repetition.Required,
            Array.Empty<Node>(), LogicalType.Interval()).ConvertedType);
        Assert.Equal(ConvertedType.List, new GroupNode("list", Repetition.Required,
            Array.Empty<Node>(), LogicalType.List()).ConvertedType);
        Assert.Equal(ConvertedType.Map, new GroupNode("map", Repetition.Required,
            Array.Empty<Node>(), LogicalType.Map()).ConvertedType);
        Assert.Equal(ConvertedType.NA, new GroupNode("null", Repetition.Required,
            Array.Empty<Node>(), LogicalType.Null()).ConvertedType);
        Assert.Equal(LogicalTypeEnum.Float16, LogicalType.Float16().Type);
    }

    [Fact]
    public void TypedStatisticsDateConversionsJsonStringsAndReaderFactoriesMatchReference()
    {
        using var stream = new System.IO.MemoryStream();
        using var output = new IO.ManagedOutputStream(stream, leaveOpen: true);
        var columns = new Column[]
        {
            new Column<int?>("opt_int"),
            new Column<Date>("date"),
            new Column<Date?>("opt_date"),
            new Column<DateTime>("date_dt", LogicalType.Date()),
            new Column<string>("json", LogicalType.Json()),
            new Column<string>("enum_col", LogicalType.Enum()),
            new Column<string>("bson_col", LogicalType.Bson())
        };
        using (var writer = new ParquetFileWriter(output, columns))
        {
            using var rowGroup = writer.AppendRowGroup();
            rowGroup.NextColumn().LogicalWriter<int?>().WriteBatch(new int?[] { 10, null, 30 });
            rowGroup.NextColumn().LogicalWriter().Apply(new WriteArrayVisitor(new[] { new Date(1970, 1, 1), new Date(2025, 3, 15), new Date(1969, 12, 31) }));
            rowGroup.NextColumn().LogicalWriter<Date?>().WriteBatch(new Date?[] { new Date(2020, 1, 2), null, new Date(2024, 2, 29) });
            rowGroup.NextColumn().LogicalWriter<DateTime>().WriteBatch(new[] { new DateTime(1970, 1, 2), new DateTime(2025, 1, 1), new DateTime(1969, 12, 31) });
            rowGroup.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "{\"a\":1}", "{\"b\":2}", "{\"c\":3}" });
            rowGroup.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "A", "B", "C" });
            rowGroup.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "x", "y", "z" });
            writer.Close();
        }

        var bytes = stream.ToArray();
        using var reader = new ParquetFileReader(new System.IO.MemoryStream(bytes));
        using var refReader = new ParquetSharp.ParquetFileReader(new ParquetSharp.IO.ManagedRandomAccessFile(new System.IO.MemoryStream(bytes)));

        var chunk = reader.RowGroup(0).MetaData.GetColumnChunkMetaData(0);
        var refChunk = refReader.RowGroup(0).MetaData.GetColumnChunkMetaData(0);
        var stats = Assert.IsType<Statistics<int>>(chunk.Statistics);
        var refStats = Assert.IsType<ParquetSharp.Statistics<int>>(refChunk.Statistics);
        Assert.Equal(refChunk.NumValues, chunk.NumValues);
        Assert.Equal(refStats.NumValues, stats.NumValues);
        Assert.Equal(refStats.NullCount, stats.NullCount);
        Assert.Equal(refStats.Min, stats.Min);
        Assert.Equal(refStats.Max, stats.Max);

        var customTypeFactory = new LogicalTypeFactory { DateAsDateOnly = true };
        var customConverterFactory = new LogicalReadConverterFactory();
        reader.LogicalTypeFactory = customTypeFactory;
        reader.LogicalReadConverterFactory = customConverterFactory;
        using var group = reader.RowGroup(0);
        var col1 = group.Column(1);
        Assert.Same(customTypeFactory, col1.LogicalTypeFactory);
        Assert.Same(customConverterFactory, col1.LogicalReadConverterFactory);
        Assert.Equal(typeof(DateOnly), col1.LogicalReader().Apply(new LogicalReaderTypeVisitor()));
        Assert.Equal(new[] { new Date(1970, 1, 1), new Date(2025, 3, 15), new Date(1969, 12, 31) }, group.Column(1).LogicalReader<Date>().ReadAll(3));
        Assert.Equal(new Date?[] { new Date(2020, 1, 2), null, new Date(2024, 2, 29) }, group.Column(2).LogicalReader<Date?>().ReadAll(3));
        Assert.Equal(new[] { new DateTime(1970, 1, 2), new DateTime(2025, 1, 1), new DateTime(1969, 12, 31) }, group.Column(3).LogicalReader<DateTime>().ReadAll(3));
        Assert.Equal(new[] { "{\"a\":1}", "{\"b\":2}", "{\"c\":3}" }, group.Column(4).LogicalReader<string>().ReadAll(3));
        Assert.Equal(new[] { "A", "B", "C" }, group.Column(5).LogicalReader<string>().ReadAll(3));

        reader.LogicalTypeFactory = LogicalTypeFactory.Default;
        using var defaultGroup = reader.RowGroup(0);
        Assert.Equal(typeof(Date), defaultGroup.Column(1).LogicalReader().Apply(new LogicalReaderTypeVisitor()));
        Assert.IsType<LogicalColumnReader<Date>>(defaultGroup.Column(1).LogicalReader());

        using var schemaRoot = Column.CreateSchemaNode(columns);
        Assert.Equal("schema", schemaRoot.Name);
        var sorting = new WriterProperties.SortingColumn(0);
        Assert.False(sorting.IsDescending);
        Assert.False(sorting.NullsFirst);
        var cacheOptions = new CacheOptions(1024, 4096, true);
        Assert.Equal(0, cacheOptions.prefetch_limit);
        using var resizable = new IO.ResizableBuffer();
        Assert.Equal(128, resizable.Capacity);
        Assert.Equal("1970-01-01", new DateTimeNanos(123).ToString("yyyy-MM-dd"));
    }

    private sealed class WriteArrayVisitor : ILogicalColumnWriterVisitor<bool>
    {
        private readonly Array _values;
        public WriteArrayVisitor(Array values) => _values = values;
        public bool OnLogicalColumnWriter<TValue>(LogicalColumnWriter<TValue> columnWriter)
        {
            columnWriter.WriteBatch((TValue[])_values);
            return true;
        }
    }

    private sealed class LogicalReaderTypeVisitor : ILogicalColumnReaderVisitor<Type>
    {
        public Type OnLogicalColumnReader<TValue>(LogicalColumnReader<TValue> columnReader)
        {
            _ = columnReader.ReadAll(3);
            return typeof(TValue);
        }
    }

    private static ConvertedType ToConvertedType(LogicalType logicalType) => logicalType switch
    {
        StringLogicalType => ConvertedType.UTF8,
        IntLogicalType { BitWidth: 32, IsSigned: true } => ConvertedType.Int32,
        _ => ConvertedType.None
    };

    private sealed class DescriptorTypeVisitor : IColumnDescriptorVisitor<string>
    {
        public string OnColumnDescriptor<TPhysical, TLogical, TElement>() =>
            $"{typeof(TPhysical).Name}/{typeof(TLogical).Name}/{typeof(TElement).Name}";
    }
}
