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
