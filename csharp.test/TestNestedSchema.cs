using System;
using System.IO;
using ParquetSharpRust.Schema;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestNestedSchema
{
    [Theory]
    [InlineData(9, PhysicalType.Int32, false)]
    [InlineData(18, PhysicalType.Int64, false)]
    [InlineData(29, PhysicalType.FixedLenByteArray, false)]
    [InlineData(9, PhysicalType.Int32, true)]
    [InlineData(18, PhysicalType.Int64, true)]
    [InlineData(29, PhysicalType.FixedLenByteArray, true)]
    public void NestedDecimalsPreservePhysicalStorageWithIndexesAndSelectiveEncryption(
        int precision, PhysicalType physicalType, bool encrypted)
    {
        var key = new byte[16];
        Array.Fill(key, (byte)37);
        using var columnEncryption = new ColumnEncryptionPropertiesBuilder("parent.amount").Key(key).Build();
        using var encryption = new FileEncryptionPropertiesBuilder(key)
            .EncryptedColumns(new[] { columnEncryption }).Build();
        using var leaf = new PrimitiveNode("amount", Repetition.Optional,
            LogicalType.Decimal(precision, 2), physicalType,
            physicalType == PhysicalType.FixedLenByteArray ? 16 : -1, 42);
        using var schema = new GroupNode("schema", Repetition.Required, new Node[]
        {
            new GroupNode("parent", Repetition.Required, new Node[] { leaf })
        });
        using var builder = new WriterPropertiesBuilder();
        builder.DisableStoreDecimalAsInteger();
        if (encrypted) builder.Encryption(encryption).EnableWritePageIndex();
        else builder.DisableWritePageIndex().EnableWritePageIndex("parent.amount");
        using var properties = builder.Build();
        using var stream = new MemoryStream();
        var values = new decimal?[] { 12.34m, null, -56.78m };
        using (var writer = new ParquetFileWriter(stream, schema, properties, leaveOpen: true))
        {
            Assert.Equal(physicalType, writer.Schema.Column(0).PhysicalType);
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<decimal?>().WriteBatch(values);
            writer.Close();
        }
        using var columnDecryption = new ColumnDecryptionPropertiesBuilder("parent.amount").Key(key).Build();
        using var decryption = new FileDecryptionPropertiesBuilder()
            .FooterKey(key).ColumnKeys(new[] { columnDecryption }).Build();
        using var readerProperties = new ReaderProperties();
        if (encrypted) readerProperties.FileDecryptionProperties = decryption;
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()), readerProperties);
        Assert.Equal(physicalType, reader.FileMetaData.Schema.Column(0).PhysicalType);
        Assert.Equal(42, reader.FileMetaData.Schema.Column(0).SchemaNode.FieldId);
        Assert.Equal(values, reader.RowGroup(0).Column(0).LogicalReader<decimal?>().ReadAll(values.Length));

        using var referenceColumn = new ParquetSharp.ColumnDecryptionPropertiesBuilder("parent.amount").Key(key).Build();
        using var referenceDecryption = new ParquetSharp.FileDecryptionPropertiesBuilder()
            .FooterKey(key).ColumnKeys(new[] { referenceColumn }).Build();
        using var referenceProperties = ParquetSharp.ReaderProperties.GetDefaultReaderProperties();
        if (encrypted) referenceProperties.FileDecryptionProperties = referenceDecryption;
        using var access = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(stream.ToArray()));
        using var reference = new ParquetSharp.ParquetFileReader(access, referenceProperties);
        using var referenceGroup = reference.RowGroup(0);
        Assert.Equal((ParquetSharp.PhysicalType)physicalType, reference.FileMetaData.Schema.Column(0).PhysicalType);
        Assert.Equal(values, referenceGroup.Column(0).LogicalReader<decimal?>().ReadAll(values.Length));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExternalNanosecondsArePreservedAndNeverReadAsMicroseconds(bool timestamp)
    {
        using var stream = new MemoryStream();
        using var annotation = timestamp
            ? ParquetSharp.LogicalType.Timestamp(true, ParquetSharp.TimeUnit.Nanos)
            : ParquetSharp.LogicalType.Time(true, ParquetSharp.TimeUnit.Nanos);
        using var leaf = new ParquetSharp.Schema.PrimitiveNode("value", ParquetSharp.Repetition.Required,
            annotation, ParquetSharp.PhysicalType.Int64);
        using var root = new ParquetSharp.Schema.GroupNode("schema", ParquetSharp.Repetition.Required,
            new ParquetSharp.Schema.Node[] { leaf });
        var values = new[] { 1234567890L, 9876543210L };
        using (var writer = new ParquetSharp.ParquetFileWriter(stream, root,
            new ParquetSharp.WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            ((ParquetSharp.ColumnWriter<long>)group.NextColumn()).WriteBatch(values);
            writer.Close();
        }
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        var descriptor = reader.FileMetaData.Schema.Column(0);
        using var logicalType = descriptor.LogicalType;
        if (timestamp) Assert.Equal(TimeUnit.Nanos, Assert.IsType<TimestampLogicalType>(logicalType).TimeUnit);
        else Assert.Equal(TimeUnit.Nanos, Assert.IsType<TimeLogicalType>(logicalType).TimeUnit);
        Assert.Equal(annotation.ToString(), logicalType.ToString());
        var physical = Assert.IsType<ColumnReader<long>>(reader.RowGroup(0).Column(0));
        var actual = new long[2];
        Assert.Equal(2, physical.ReadBatch(2, actual, out var valuesRead));
        Assert.Equal(2, valuesRead);
        Assert.Equal(values, actual);
        using var inferred = physical.LogicalReader();
        Assert.NotNull(inferred);
        Assert.Throws<NotSupportedException>(() => physical.LogicalReader<DateTime>());
        Assert.Throws<NotSupportedException>(() => physical.LogicalReader<TimeSpan>());
        Assert.Equal(timestamp ? typeof(DateTimeNanos) : typeof(TimeSpanNanos),
            descriptor.GetSystemTypes(LogicalTypeFactory.Default, null).Item2);
        Assert.Throws<NotSupportedException>(() => new Column(
            timestamp ? typeof(DateTime) : typeof(TimeSpan), "value", logicalType));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PathAndOutputAdapterAcceptNestedSchema(bool usePath)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".parquet");
        try
        {
            using var stream = new MemoryStream();
            using var adapter = new IO.OutputStream(stream, leaveOpen: true);
            using var schema = new GroupNode("schema", Repetition.Required, new Node[]
            {
                new GroupNode("parent", Repetition.Required,
                    new[] { new Column<long>("value").CreateSchemaNode() }, LogicalType.None())
            }, LogicalType.None());
            var properties = new WriterPropertiesBuilder().Build();
            using (var writer = usePath
                ? new ParquetFileWriter(path, schema, properties)
                : new ParquetFileWriter(adapter, schema, properties))
            {
                using var group = writer.AppendRowGroup();
                group.NextColumn().LogicalWriter<long>().WriteBatch(new[] { 10L, 20L });
                writer.Close();
            }
            using var reader = usePath
                ? new ParquetFileReader(path)
                : new ParquetFileReader(new MemoryStream(stream.ToArray()));
            Assert.Equal("parent.value", reader.FileMetaData.Schema.Column(0).Path.ToDotString());
            Assert.Equal(new[] { 10L, 20L }, reader.RowGroup(0).Column(0).LogicalReader<long>().ReadAll(2));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void NestedLeavesRoundTripWithReferenceReaderAndVisitors()
    {
        using var schema = CreateSchema();
        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            Assert.NotSame(schema, writer.Schema.SchemaRoot);
            Assert.True(schema.Equals(writer.Schema.SchemaRoot));
            Assert.Equal(0, writer.Schema.ColumnIndex("left.id"));
            Assert.Equal(1, writer.Schema.ColumnIndex("right.inner.id"));
            Assert.Equal(-1, writer.Schema.ColumnIndex("id"));
            Assert.Equal(new[] { "right", "inner", "id" }, writer.Schema.Column(1).Path.ToDotVector());
            Assert.Same(writer.Schema.GroupNode.Field(1), writer.Schema.ColumnRoot(1));
            Assert.Equal(1, writer.Schema.ColumnIndex(writer.Schema.Column(1).SchemaNode));
            Assert.Equal(-1, writer.Schema.ColumnIndex(schema.Field(0)));
            Assert.Equal((typeof(int), typeof(int), typeof(Nested<Nested<int?>>)),
                writer.Schema.Column(1).Apply(LogicalTypeFactory.Default, null, true, new DescriptorVisitor()));
            using var group = writer.AppendRowGroup();
            var first = group.NextColumn();
            Assert.Same(writer.Schema.Column(0), first.ColumnDescriptor);
            first.LogicalWriter<int>().WriteBatch(new[] { 1, 2 });
            first.LogicalWriter<int>().WriteBatch(new[] { 3, 4 });
            group.NextColumn().LogicalWriter<int?>().WriteBatch(new int?[] { null, 20, 30, null });
            group.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "", "hello", "nested", "last" });
            writer.Close();
        }

        using (var reader = new ParquetFileReader(new MemoryStream(stream.ToArray())))
        {
            var actual = reader.FileMetaData.Schema;
            Assert.True(schema.Equals(actual.SchemaRoot));
            Assert.Equal("nested_root", actual.Name);
            Assert.Equal(7, actual.GroupNode.Field(1).FieldId);
            Assert.Equal(13, actual.Column(1).SchemaNode.FieldId);
            Assert.Equal(1, actual.Column(1).MaxDefinitionLevel);
            Assert.Equal(0, actual.Column(1).MaxRepetitionLevel);
            using var group = reader.RowGroup(0);
            Assert.Equal(new[] { 1, 2, 3, 4 }, group.Column(0).LogicalReader<int>().ReadAll(4));
            Assert.Equal(new int?[] { null, 20, 30, null }, group.Column(1).LogicalReader<int?>().ReadAll(4));
            Assert.Equal(new[] { "", "hello", "nested", "last" }, group.Column(2).LogicalReader<string>().ReadAll(4));
            var nested = group.Column(1).LogicalReader(true).Apply(new NestedReaderVisitor());
            Assert.Equal(4, nested.Length);
            Assert.Null(nested[0].Value.Value);
            Assert.Equal(20, nested[1].Value.Value);
            Assert.Equal(30, nested[2].Value.Value);
            Assert.Null(nested[3].Value.Value);
        }

        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(stream.ToArray()));
        using var reference = new ParquetSharp.ParquetFileReader(input);
        Assert.Equal(new[] { "right", "inner", "id" }, reference.FileMetaData.Schema.Column(1).Path.ToDotVector());
        using var referenceGroup = reference.RowGroup(0);
        Assert.Equal(new[] { 1, 2, 3, 4 }, referenceGroup.Column(0).LogicalReader<int>().ReadAll(4));
        Assert.Equal(new int?[] { null, 20, 30, null }, referenceGroup.Column(1).LogicalReader<int?>().ReadAll(4));
        Assert.Equal(new[] { "", "hello", "nested", "last" }, referenceGroup.Column(2).LogicalReader<string>().ReadAll(4));
    }

    [Fact]
    public void ReferenceNestedValuesAreReadable()
    {
        using var stream = new MemoryStream();
        using var leaf = new ParquetSharp.Schema.PrimitiveNode("value", ParquetSharp.Repetition.Optional,
            ParquetSharp.LogicalType.Int(32, false), ParquetSharp.PhysicalType.Int32, 0, 21);
        using var child = new ParquetSharp.Schema.GroupNode("parent", ParquetSharp.Repetition.Required,
            new ParquetSharp.Schema.Node[] { leaf }, null, 8);
        using var root = new ParquetSharp.Schema.GroupNode("schema", ParquetSharp.Repetition.Required,
            new ParquetSharp.Schema.Node[] { child }, null);
        using (var writer = new ParquetSharp.ParquetFileWriter(stream, root,
            new ParquetSharp.WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<ParquetSharp.Nested<uint?>>().WriteBatch(new[]
            {
                new ParquetSharp.Nested<uint?>(uint.MaxValue),
                new ParquetSharp.Nested<uint?>(null),
                new ParquetSharp.Nested<uint?>(0)
            });
            writer.Close();
        }
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        Assert.Equal((typeof(int), typeof(uint), typeof(Nested<uint?>)),
            reader.FileMetaData.Schema.Column(0).Apply(LogicalTypeFactory.Default, null, true, new DescriptorVisitor()));
        Assert.Equal(new uint?[] { uint.MaxValue, null, 0 }, reader.RowGroup(0).Column(0).LogicalReader<uint?>().ReadAll(3));
    }

    [Theory]
    [InlineData(Repetition.Repeated)]
    public void UnsupportedGroupsAreRejectedBeforeOpeningOutput(Repetition repetition)
    {
        using var schema = new GroupNode("schema", Repetition.Required, new Node[]
        {
            new GroupNode("unsupported", repetition, new[] { new Column<int>("value").CreateSchemaNode() }, LogicalType.None())
        }, LogicalType.None());
        using var stream = new MemoryStream();
        Assert.Throws<NotSupportedException>(() =>
            new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true));
        Assert.Equal(0, stream.Length);
        Assert.True(stream.CanWrite);
    }

    [Fact]
    public void RepeatedPrimitiveWritingIsRejected()
    {
        using var schema = new GroupNode("schema", Repetition.Required, new Node[]
        {
            new PrimitiveNode("values", Repetition.Repeated, LogicalType.None(), PhysicalType.Int32, 0)
        }, LogicalType.None());
        using var stream = new MemoryStream();
        Assert.Throws<NotSupportedException>(() =>
            new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true));
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public void OptionalGroupValuesAreReadable()
    {
        using var stream = new MemoryStream();
        using var leaf = new ParquetSharp.Schema.PrimitiveNode("value", ParquetSharp.Repetition.Required,
            ParquetSharp.LogicalType.None(), ParquetSharp.PhysicalType.Int32, 0);
        using var child = new ParquetSharp.Schema.GroupNode("optional", ParquetSharp.Repetition.Optional,
            new ParquetSharp.Schema.Node[] { leaf }, null);
        using var root = new ParquetSharp.Schema.GroupNode("schema", ParquetSharp.Repetition.Required,
            new ParquetSharp.Schema.Node[] { child }, null);
        using (var writer = new ParquetSharp.ParquetFileWriter(stream, root,
            new ParquetSharp.WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            ((ParquetSharp.ColumnWriter<int>)group.NextColumn()).WriteBatch(3,
                new short[] { 1, 0, 1 }, new short[] { 0, 0, 0 }, new[] { 10, 30 });
            writer.Close();
        }
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        Assert.Equal(Repetition.Optional, reader.FileMetaData.Schema.GroupNode.Field(0).Repetition);
        Assert.Equal(typeof(Nested<int>?), reader.FileMetaData.Schema.Column(0)
            .GetSystemTypes(LogicalTypeFactory.Default, null, true).Item3);
        var actual = reader.RowGroup(0).Column(0).LogicalReader<Nested<int>?>().ReadAll(3);
        Assert.Equal(10, actual[0]!.Value.Value);
        Assert.Null(actual[1]);
        Assert.Equal(30, actual[2]!.Value.Value);
    }

    [Fact]
    public void NodesCloneAndFailedConstructionDoesNotCaptureFields()
    {
        using var schema = CreateSchema();
        using var clone = (GroupNode)schema.DeepClone();
        Assert.True(schema.Equals(clone));
        Assert.NotSame(schema.Field(1), clone.Field(1));
        Assert.Same(clone, clone.Field(1).Parent);
        Assert.Equal(NodeType.Group, clone.NodeType);
        Assert.Equal(NodeType.Primitive, ((GroupNode)clone.Field(0)).Field(0).NodeType);
        Assert.Equal(1, clone.FieldIndex("right"));
        Assert.Equal(1, clone.FieldIndex(clone.Field(1)));
        Assert.Equal(-1, clone.FieldIndex(schema.Field(1)));
        using var a = new Column<int>("duplicate").CreateSchemaNode();
        using var b = new Column<int>("duplicate").CreateSchemaNode();
        Assert.Throws<ArgumentException>(() =>
            new GroupNode("bad", Repetition.Required, new[] { a, b }, LogicalType.None()));
        Assert.Null(a.Parent);
        Assert.Null(b.Parent);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PrimitiveNode("invalid", (Repetition)100, LogicalType.None(), PhysicalType.Int32, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PrimitiveNode("invalid", Repetition.Required, LogicalType.None(), PhysicalType.Undefined, 0));
        using var defaultLength = new PrimitiveNode("value", Repetition.Required, LogicalType.None(), PhysicalType.Int32);
        using var defaultGroup = new GroupNode("default", Repetition.Required, new Node[] { defaultLength }, fieldId: 5);
        Assert.Equal(-1, defaultLength.TypeLength);
        Assert.IsType<NoneLogicalType>(defaultGroup.LogicalType);
        Assert.Equal(5, defaultGroup.FieldId);
    }

    [Fact]
    public void ListTreeAnnotationsArePreservedWithArrayTypes()
    {
        using var stream = new MemoryStream();
        using var element = new ParquetSharp.Schema.PrimitiveNode("element", ParquetSharp.Repetition.Optional,
            ParquetSharp.LogicalType.None(), ParquetSharp.PhysicalType.Int32, 0);
        using var list = new ParquetSharp.Schema.GroupNode("list", ParquetSharp.Repetition.Repeated,
            new ParquetSharp.Schema.Node[] { element }, null);
        using var values = new ParquetSharp.Schema.GroupNode("values", ParquetSharp.Repetition.Optional,
            new ParquetSharp.Schema.Node[] { list }, ParquetSharp.LogicalType.List());
        using var root = new ParquetSharp.Schema.GroupNode("schema", ParquetSharp.Repetition.Required,
            new ParquetSharp.Schema.Node[] { values }, null);
        using (var writer = new ParquetSharp.ParquetFileWriter(stream, root,
            new ParquetSharp.WriterPropertiesBuilder().Build(), leaveOpen: true))
            writer.Close();
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        var schema = reader.FileMetaData.Schema;
        var actualList = Assert.IsType<GroupNode>(schema.GroupNode.Field(0));
        Assert.IsType<ListLogicalType>(actualList.LogicalType);
        Assert.Equal(Repetition.Repeated, actualList.Field(0).Repetition);
        Assert.Equal(new[] { "values", "list", "element" }, schema.Column(0).Path.ToDotVector());
        Assert.Equal(typeof(int?[]), schema.Column(0).Apply(LogicalTypeFactory.Default, new DescriptorVisitor()).Item3);
        using var output = new MemoryStream();
        using var copy = new ParquetFileWriter(output, schema.GroupNode, new WriterPropertiesBuilder().Build());
        copy.Close();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FileLogicalTypeGroupRoundTripsAndSupportsNestedWrites(bool encrypted)
    {
        var key = new byte[16];
        Array.Fill(key, (byte)53);
        using var fileGroup = new GroupNode("attachment", Repetition.Optional, new Node[]
        {
            new PrimitiveNode("uri", Repetition.Optional, LogicalType.String(), PhysicalType.ByteArray, -1, 1),
            new PrimitiveNode("offset", Repetition.Optional, LogicalType.None(), PhysicalType.Int64, -1, 2),
            new PrimitiveNode("size", Repetition.Optional, LogicalType.None(), PhysicalType.Int64, -1, 3),
            new PrimitiveNode("content_type", Repetition.Optional, LogicalType.String(), PhysicalType.ByteArray, -1, 4),
            new PrimitiveNode("checksum", Repetition.Optional, LogicalType.String(), PhysicalType.ByteArray, -1, 5),
            new PrimitiveNode("inline", Repetition.Optional, LogicalType.None(), PhysicalType.ByteArray, -1, 6)
        }, LogicalType.File(), fieldId: 10);
        using var requiredFileGroup = new GroupNode("required_file", Repetition.Required, new Node[]
        {
            new PrimitiveNode("uri", Repetition.Optional, LogicalType.String(), PhysicalType.ByteArray, -1, 7)
        }, LogicalType.File(), fieldId: 11);
        using var schema = new GroupNode("schema", Repetition.Required, new Node[]
        {
            fileGroup,
            requiredFileGroup
        });

        var uris = new Nested<string?>?[]
        {
            new("s3://bucket/file1.bin"),
            null,
            new((string?)null)
        };
        var offsets = new Nested<long?>?[]
        {
            new(0L),
            null,
            new((long?)null)
        };
        var sizes = new Nested<long?>?[]
        {
            new(1024L),
            null,
            new(4L)
        };
        var contentTypes = new Nested<string?>?[]
        {
            new("application/octet-stream"),
            null,
            new("application/octet-stream")
        };
        var checksums = new Nested<string?>?[]
        {
            new("sha256:abc"),
            null,
            new((string?)null)
        };
        var inlineData = new Nested<byte[]?>?[]
        {
            new((byte[]?)null),
            null,
            new(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF })
        };
        var requiredUris = new string?[] { "a.bin", null, "c.bin" };

        using var encryption = new FileEncryptionPropertiesBuilder(key).Build();
        using var writerPropsBuilder = new WriterPropertiesBuilder();
        if (encrypted) writerPropsBuilder.Encryption(encryption);
        using var writerProps = writerPropsBuilder.Build();

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, schema, writerProps, leaveOpen: true))
        {
            var actualFileGroup = Assert.IsType<GroupNode>(writer.Schema.GroupNode.Field(0));
            Assert.IsType<FileLogicalType>(actualFileGroup.LogicalType);
            Assert.Equal(LogicalTypeEnum.File, actualFileGroup.LogicalType.Type);
            Assert.Equal(ConvertedType.None, actualFileGroup.ConvertedType);
            Assert.Equal(10, actualFileGroup.FieldId);
            Assert.Equal(2, writer.Schema.Column(0).MaxDefinitionLevel);
            Assert.Equal(0, writer.Schema.Column(0).MaxRepetitionLevel);

            var actualRequiredGroup = Assert.IsType<GroupNode>(writer.Schema.GroupNode.Field(1));
            Assert.IsType<FileLogicalType>(actualRequiredGroup.LogicalType);
            Assert.Equal(11, actualRequiredGroup.FieldId);
            Assert.Equal(1, writer.Schema.Column(6).MaxDefinitionLevel);

            using var rg = writer.AppendRowGroup();
            rg.NextColumn().LogicalWriter<Nested<string?>?>().WriteBatch(uris);
            rg.NextColumn().LogicalWriter<Nested<long?>?>().WriteBatch(offsets);
            rg.NextColumn().LogicalWriter<Nested<long?>?>().WriteBatch(sizes);
            rg.NextColumn().LogicalWriter<Nested<string?>?>().WriteBatch(contentTypes);
            rg.NextColumn().LogicalWriter<Nested<string?>?>().WriteBatch(checksums);
            rg.NextColumn().LogicalWriter<Nested<byte[]?>?>().WriteBatch(inlineData);
            rg.NextColumn().LogicalWriter<string?>().WriteBatch(requiredUris);
            writer.Close();
        }

        using var decryption = new FileDecryptionPropertiesBuilder().FooterKey(key).Build();
        using var readerProps = new ReaderProperties();
        if (encrypted) readerProps.FileDecryptionProperties = decryption;

        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()), readerProps);
        var readSchema = reader.FileMetaData.Schema;
        Assert.True(schema.Equals(readSchema.SchemaRoot));

        var readFileGroup = Assert.IsType<GroupNode>(readSchema.GroupNode.Field(0));
        Assert.IsType<FileLogicalType>(readFileGroup.LogicalType);
        Assert.Equal(LogicalTypeEnum.File, readFileGroup.LogicalType.Type);
        Assert.Equal(10, readFileGroup.FieldId);

        var readRequiredGroup = Assert.IsType<GroupNode>(readSchema.GroupNode.Field(1));
        Assert.IsType<FileLogicalType>(readRequiredGroup.LogicalType);
        Assert.Equal(11, readRequiredGroup.FieldId);

        using var readRg = reader.RowGroup(0);
        Assert.Equal(uris, readRg.Column(0).LogicalReader<Nested<string?>?>().ReadAll(3));
        Assert.Equal(offsets, readRg.Column(1).LogicalReader<Nested<long?>?>().ReadAll(3));
        Assert.Equal(sizes, readRg.Column(2).LogicalReader<Nested<long?>?>().ReadAll(3));
        Assert.Equal(contentTypes, readRg.Column(3).LogicalReader<Nested<string?>?>().ReadAll(3));
        Assert.Equal(checksums, readRg.Column(4).LogicalReader<Nested<string?>?>().ReadAll(3));
        var readInline = readRg.Column(5).LogicalReader<Nested<byte[]?>?>().ReadAll(3);
        Assert.Null(readInline[0]!.Value.Value);
        Assert.Null(readInline[1]);
        Assert.Equal(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }, readInline[2]!.Value.Value);
        Assert.Equal(requiredUris, readRg.Column(6).LogicalReader<string?>().ReadAll(3));

        // Verify schema can be re-used to construct another ParquetFileWriter
        using var copyStream = new MemoryStream();
        using var copyWriter = new ParquetFileWriter(copyStream, readSchema.GroupNode, new WriterPropertiesBuilder().Build());
        Assert.True(readSchema.SchemaRoot.Equals(copyWriter.Schema.SchemaRoot));
        copyWriter.Close();
    }

    [Fact]
    public void FileLogicalTypeValidationRejectsInvalidPlacements()
    {
        // Primitive leaf with FileLogicalType is rejected
        Assert.Throws<NotSupportedException>(() =>
        {
            using var badLeaf = new PrimitiveNode("bad", Repetition.Required, LogicalType.File(), PhysicalType.ByteArray);
            using var root = new GroupNode("schema", Repetition.Required, new Node[] { badLeaf });
            using var stream = new MemoryStream();
            using var writer = new ParquetFileWriter(stream, root, new WriterPropertiesBuilder().Build());
        });

        // Root group with FileLogicalType is rejected
        Assert.Throws<NotSupportedException>(() =>
        {
            using var leaf = new PrimitiveNode("uri", Repetition.Optional, LogicalType.String(), PhysicalType.ByteArray);
            using var root = new GroupNode("schema", Repetition.Required, new Node[] { leaf }, LogicalType.File());
            using var stream = new MemoryStream();
            using var writer = new ParquetFileWriter(stream, root, new WriterPropertiesBuilder().Build());
        });

        // Directly repeated FILE group is rejected
        Assert.Throws<NotSupportedException>(() =>
        {
            using var leaf = new PrimitiveNode("uri", Repetition.Optional, LogicalType.String(), PhysicalType.ByteArray);
            using var repeatedFile = new GroupNode("files", Repetition.Repeated, new Node[] { leaf }, LogicalType.File());
            using var root = new GroupNode("schema", Repetition.Required, new Node[] { repeatedFile });
            using var stream = new MemoryStream();
            using var writer = new ParquetFileWriter(stream, root, new WriterPropertiesBuilder().Build());
        });

        // Unrecognized field name inside FILE group is rejected
        Assert.Throws<NotSupportedException>(() =>
        {
            using var leaf = new PrimitiveNode("unknown_field", Repetition.Optional, LogicalType.String(), PhysicalType.ByteArray);
            using var fileGroup = new GroupNode("files", Repetition.Optional, new Node[] { leaf }, LogicalType.File());
            using var root = new GroupNode("schema", Repetition.Required, new Node[] { fileGroup });
            using var stream = new MemoryStream();
            using var writer = new ParquetFileWriter(stream, root, new WriterPropertiesBuilder().Build());
        });

        // Required field inside FILE group is rejected
        Assert.Throws<NotSupportedException>(() =>
        {
            using var leaf = new PrimitiveNode("uri", Repetition.Required, LogicalType.String(), PhysicalType.ByteArray);
            using var fileGroup = new GroupNode("files", Repetition.Optional, new Node[] { leaf }, LogicalType.File());
            using var root = new GroupNode("schema", Repetition.Required, new Node[] { fileGroup });
            using var stream = new MemoryStream();
            using var writer = new ParquetFileWriter(stream, root, new WriterPropertiesBuilder().Build());
        });

        // Annotated INT64 on size field inside FILE group is rejected (must be unannotated INT64)
        Assert.Throws<NotSupportedException>(() =>
        {
            using var leaf = new PrimitiveNode("size", Repetition.Optional, LogicalType.Int(64, true), PhysicalType.Int64);
            using var fileGroup = new GroupNode("files", Repetition.Optional, new Node[] { leaf }, LogicalType.File());
            using var root = new GroupNode("schema", Repetition.Required, new Node[] { fileGroup });
            using var stream = new MemoryStream();
            using var writer = new ParquetFileWriter(stream, root, new WriterPropertiesBuilder().Build());
        });
    }

    private static GroupNode CreateSchema() => new GroupNode("nested_root", Repetition.Required, new Node[]
    {
        new GroupNode("left", Repetition.Required, new[] { new Column<int>("id").CreateSchemaNode() }, LogicalType.None()),
        new GroupNode("right", Repetition.Required, new Node[]
        {
            new GroupNode("inner", Repetition.Required,
                new[] { new Column<int?>("id", fieldId: 13).CreateSchemaNode() }, LogicalType.None()),
            new PrimitiveNode("text", Repetition.Required, LogicalType.String(), PhysicalType.ByteArray, 0)
        }, LogicalType.None(), 7)
    }, LogicalType.None());

    private sealed class DescriptorVisitor : IColumnDescriptorVisitor<(Type, Type, Type)>
    {
        public (Type, Type, Type) OnColumnDescriptor<TPhysical, TLogical, TElement>() =>
            (typeof(TPhysical), typeof(TLogical), typeof(TElement));
    }

    private sealed class NestedReaderVisitor : ILogicalColumnReaderVisitor<Nested<Nested<int?>>[]>
    {
        public Nested<Nested<int?>>[] OnLogicalColumnReader<TElement>(LogicalColumnReader<TElement> reader) =>
            Assert.IsType<LogicalColumnReader<Nested<Nested<int?>>>>(reader).ReadAll(4);
    }
}
