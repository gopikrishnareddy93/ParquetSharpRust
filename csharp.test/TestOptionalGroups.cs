using System;
using System.IO;
using ParquetSharpRust.Schema;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestOptionalGroups
{
    [Fact]
    public void OptionalGroupsRequireNestingForWritesAndAllowFlattenedReads()
    {
        using var stream = new MemoryStream();
        using var referenceStream = new MemoryStream();
        var values = new int?[] { null, 10, null, 30 };
        var nested = new Nested<Nested<int?>?>?[]
        {
            null, new(new Nested<int?>(10)), new(null), new(new Nested<int?>(30))
        };
        using var schema = new GroupNode("schema", Repetition.Required, new Node[]
        {
            new GroupNode("outer", Repetition.Optional, new Node[]
            {
                new GroupNode("inner", Repetition.Optional, new[] { new Column<int?>("value").CreateSchemaNode() })
            })
        });
        using (var writer = new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            var column = group.NextColumn();
            Assert.Throws<InvalidCastException>(() => column.LogicalWriter<int?>());
            Assert.Throws<NotSupportedException>(() => column.LogicalWriterOverride<int?>());
            Assert.IsType<LogicalColumnWriter<Nested<Nested<int?>?>?>>(column.LogicalWriter()).WriteBatch(nested);
            writer.Close();
        }
        using var referenceSchema = new ParquetSharp.Schema.GroupNode("schema", ParquetSharp.Repetition.Required,
            new ParquetSharp.Schema.Node[]
            {
                new ParquetSharp.Schema.GroupNode("outer", ParquetSharp.Repetition.Optional, new ParquetSharp.Schema.Node[]
                {
                    new ParquetSharp.Schema.GroupNode("inner", ParquetSharp.Repetition.Optional, new ParquetSharp.Schema.Node[]
                    {
                        new ParquetSharp.Schema.PrimitiveNode("value", ParquetSharp.Repetition.Optional,
                            ParquetSharp.LogicalType.Int(32, true), ParquetSharp.PhysicalType.Int32)
                    })
                })
            });
        using (var writer = new ParquetSharp.ParquetFileWriter(referenceStream, referenceSchema,
            new ParquetSharp.WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<ParquetSharp.Nested<ParquetSharp.Nested<int?>?>?>().WriteBatch(new
                ParquetSharp.Nested<ParquetSharp.Nested<int?>?>?[]
            {
                null, new(new ParquetSharp.Nested<int?>(10)), new(null), new(new ParquetSharp.Nested<int?>(30))
            });
            writer.Close();
        }
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        using var referenceReader = new ParquetFileReader(new MemoryStream(referenceStream.ToArray()));
        Assert.Equal(values, reader.RowGroup(0).Column(0).LogicalReader<int?>().ReadAll(values.Length));
        var actual = new short[values.Length];
        var expected = new short[values.Length];
        Assert.IsType<ColumnReader<int>>(reader.RowGroup(0).Column(0))
            .ReadBatch(values.Length, actual, default, new int[values.Length], out _);
        Assert.IsType<ColumnReader<int>>(referenceReader.RowGroup(0).Column(0))
            .ReadBatch(values.Length, expected, default, new int[values.Length], out _);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OptionalGroupsDistinguishAbsentParentsFromNullLeaves(bool referenceWrites, bool encrypted)
    {
        var key = new byte[16];
        Array.Fill(key, (byte)41);
        using var stream = new MemoryStream();
        var values = new Nested<Nested<decimal?>?>?[]
        {
            null,
            new(null),
            new(new Nested<decimal?>(null)),
            new(new Nested<decimal?>(12.34m)),
            null,
            new(new Nested<decimal?>(-56.78m)),
            new(null),
            new(new Nested<decimal?>(0m))
        };
        var referenceValues = new ParquetSharp.Nested<ParquetSharp.Nested<decimal?>?>?[values.Length];
        for (var index = 0; index < values.Length; ++index)
            if (values[index] is { } outer)
                referenceValues[index] = new(outer.Value is { } inner
                    ? new ParquetSharp.Nested<decimal?>(inner.Value) : null);

        using var encryptionColumn = new ColumnEncryptionPropertiesBuilder("outer.inner.amount").Key(key).Build();
        using var encryption = new FileEncryptionPropertiesBuilder(key).EncryptedColumns(new[] { encryptionColumn }).Build();
        using var referenceEncryptionColumn = new ParquetSharp.ColumnEncryptionPropertiesBuilder("outer.inner.amount").Key(key).Build();
        using var referenceEncryption = new ParquetSharp.FileEncryptionPropertiesBuilder(key)
            .EncryptedColumns(new[] { referenceEncryptionColumn }).Build();
        if (referenceWrites)
        {
            using var leaf = new ParquetSharp.Schema.PrimitiveNode("amount", ParquetSharp.Repetition.Optional,
                ParquetSharp.LogicalType.Decimal(9, 2), ParquetSharp.PhysicalType.FixedLenByteArray, 16, 42);
            using var inner = new ParquetSharp.Schema.GroupNode("inner", ParquetSharp.Repetition.Optional,
                new ParquetSharp.Schema.Node[] { leaf });
            using var outer = new ParquetSharp.Schema.GroupNode("outer", ParquetSharp.Repetition.Optional,
                new ParquetSharp.Schema.Node[] { inner });
            using var root = new ParquetSharp.Schema.GroupNode("schema", ParquetSharp.Repetition.Required,
                new ParquetSharp.Schema.Node[] { outer });
            using var builder = new ParquetSharp.WriterPropertiesBuilder();
            if (encrypted) builder.Encryption(referenceEncryption);
            using var writer = new ParquetSharp.ParquetFileWriter(stream, root, builder.Build(), leaveOpen: true);
            using var group = writer.AppendRowGroup();
            using var logical = group.NextColumn().LogicalWriter<ParquetSharp.Nested<ParquetSharp.Nested<decimal?>?>?>(bufferLength: 2);
            logical.WriteBatch(referenceValues, 0, 3);
            logical.WriteBatch(referenceValues, 3, values.Length - 3);
            writer.Close();
        }
        else
        {
            using var root = new GroupNode("schema", Repetition.Required, new Node[]
            {
                new GroupNode("outer", Repetition.Optional, new Node[]
                {
                    new GroupNode("inner", Repetition.Optional, new Node[]
                    {
                        new PrimitiveNode("amount", Repetition.Optional, LogicalType.Decimal(9, 2),
                            PhysicalType.FixedLenByteArray, 16, 42)
                    })
                })
            });
            using var builder = new WriterPropertiesBuilder();
            if (encrypted) builder.Encryption(encryption);
            using var writer = new ParquetFileWriter(stream, root, builder.Build(), leaveOpen: true);
            Assert.Equal(3, writer.Schema.Column(0).MaxDefinitionLevel);
            using var group = writer.AppendRowGroup();
            using var logical = group.NextColumn().LogicalWriter<Nested<Nested<decimal?>?>?>(bufferLength: 2);
            logical.WriteBatch(values, 0, 3);
            logical.WriteBatch(values, 3, values.Length - 3);
            Assert.Equal(values.Length, group.NumRows);
            writer.Close();
        }

        using var decryptionColumn = new ColumnDecryptionPropertiesBuilder("outer.inner.amount").Key(key).Build();
        using var decryption = new FileDecryptionPropertiesBuilder().FooterKey(key).ColumnKeys(new[] { decryptionColumn }).Build();
        using var properties = new ReaderProperties();
        if (encrypted) properties.FileDecryptionProperties = decryption;
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()), properties);
        var descriptor = reader.FileMetaData.Schema.Column(0);
        Assert.Equal("outer.inner.amount", descriptor.Path.ToDotString());
        Assert.Equal(42, descriptor.SchemaNode.FieldId);
        Assert.Equal(16, descriptor.TypeLength);
        Assert.Equal(typeof(Nested<Nested<decimal?>?>?), descriptor.GetSystemTypes(LogicalTypeFactory.Default, null, true).Item3);
        using var logicalReader = reader.RowGroup(0).Column(0).LogicalReader<Nested<Nested<decimal?>?>?>();
        Assert.Equal(values.AsSpan(0, 3).ToArray(), logicalReader.ReadAll(3));
        Assert.Equal(values.AsSpan(3).ToArray(), logicalReader.ReadAll(10));
        Assert.False(logicalReader.HasNext);
        using var skip = reader.RowGroup(0).Column(0).LogicalReader<Nested<Nested<decimal?>?>?>();
        Assert.Equal(2, skip.Skip(2));
        Assert.Equal(values.AsSpan(2).ToArray(), skip.ReadAll(values.Length));
        Assert.Throws<InvalidCastException>(() => reader.RowGroup(0).Column(0).LogicalReader<Nested<decimal?>?>());

        using var referenceDecryptionColumn = new ParquetSharp.ColumnDecryptionPropertiesBuilder("outer.inner.amount").Key(key).Build();
        using var referenceDecryption = new ParquetSharp.FileDecryptionPropertiesBuilder().FooterKey(key)
            .ColumnKeys(new[] { referenceDecryptionColumn }).Build();
        using var referenceProperties = ParquetSharp.ReaderProperties.GetDefaultReaderProperties();
        if (encrypted) referenceProperties.FileDecryptionProperties = referenceDecryption;
        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(stream.ToArray()));
        using var reference = new ParquetSharp.ParquetFileReader(input, referenceProperties);
        using var referenceGroup = reference.RowGroup(0);
        Assert.Equal(referenceValues, referenceGroup.Column(0)
            .LogicalReader<ParquetSharp.Nested<ParquetSharp.Nested<decimal?>?>?>().ReadAll(values.Length));
        var physical = Assert.IsType<ColumnReader<byte[]>>(reader.RowGroup(0).Column(0));
        var levels = new short[values.Length];
        physical.ReadBatch(values.Length, levels, default, new byte[values.Length][], out var read);
        Assert.Equal(3, read);
        Assert.Equal(new short[] { 0, 1, 2, 3, 0, 3, 1, 3 }, levels);
    }
}
