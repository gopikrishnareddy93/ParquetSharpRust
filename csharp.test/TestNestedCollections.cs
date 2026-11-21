using System;
using System.IO;
using System.Linq;
using ParquetSharpRust.Schema;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestNestedCollections
{
    [Fact]
    public void NanosecondListsKeepExactValuesAcrossNestedAndScalarIntegration()
    {
        using var schema = new GroupNode("schema", Repetition.Required, new Node[]
        {
            new GroupNode("values", Repetition.Optional, new Node[]
            {
                new GroupNode("list", Repetition.Repeated, new Node[]
                {
                    new PrimitiveNode("element", Repetition.Optional,
                        LogicalType.Timestamp(true, TimeUnit.Nanos), PhysicalType.Int64)
                })
            }, LogicalType.List())
        });
        DateTimeNanos?[][] expected =
        {
            new DateTimeNanos?[] { new DateTimeNanos(long.MinValue), null, new DateTimeNanos(-1) },
            Array.Empty<DateTimeNanos?>(),
            new DateTimeNanos?[] { new DateTimeNanos(long.MaxValue) }
        };
        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            var column = group.NextColumn();
            Assert.Throws<InvalidCastException>(() => column.LogicalWriter<DateTime?[]>());
            column.LogicalWriter<DateTimeNanos?[]>().WriteBatch(expected);
            writer.Close();
            Assert.Equal(expected.Length, writer.FileMetaData!.NumRows);
        }
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        AssertRows(expected, reader.RowGroup(0).Column(0).LogicalReader<DateTimeNanos?[]>().ReadAll(expected.Length));
        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(stream.ToArray()));
        using var reference = new ParquetSharp.ParquetFileReader(input);
        using var referenceGroup = reference.RowGroup(0);
        using var referenceColumn = referenceGroup.Column(0);
        using var referenceLogical = referenceColumn.LogicalReader<ParquetSharp.DateTimeNanos?[]>();
        var actual = referenceLogical.ReadAll(expected.Length);
        for (var row = 0; row < expected.Length; ++row)
            Assert.Equal(expected[row].Select(value => value?.Ticks), actual[row].Select(value => value?.Ticks));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NullableListsAndElementsInteroperateAcrossBatches(bool referenceWrites)
    {
        var expected = new int?[]?[]
        {
            null, Array.Empty<int?>(), new int?[] { null }, new int?[] { 1, null, 3 },
            Array.Empty<int?>(), null, new int?[] { -4, 5 }
        };
        using var stream = new MemoryStream();
        if (referenceWrites)
        {
            using var schema = ReferenceListSchema();
            using var writer = new ParquetSharp.ParquetFileWriter(stream, schema,
                new ParquetSharp.WriterPropertiesBuilder().Build(), leaveOpen: true);
            using var group = writer.AppendRowGroup();
            var logical = group.NextColumn().LogicalWriter<int?[]>(bufferLength: 2);
            logical.WriteBatch(expected!, 0, 3);
            logical.WriteBatch(expected!, 3, expected.Length - 3);
            writer.Close();
        }
        else
        {
            using var schema = ListSchema();
            using var properties = new WriterPropertiesBuilder().DisableDictionary()
                .EnableDictionary("values.list.element").EnableWritePageIndex("values.list.element").Build();
            using var writer = new ParquetFileWriter(stream, schema, properties, leaveOpen: true);
            Assert.Equal(3, writer.Schema.Column(0).MaxDefinitionLevel);
            Assert.Equal(1, writer.Schema.Column(0).MaxRepetitionLevel);
            using var group = writer.AppendRowGroup();
            var column = group.NextColumn();
            var logical = column.LogicalWriter<int?[]>(bufferLength: 2);
            logical.WriteBatch(expected!, 0, 3);
            logical.WriteBatch(Array.Empty<int?[]>());
            logical.WriteBatch(expected!, 3, expected.Length - 3);
            Assert.Equal(expected.Length, column.RowWritten);
            Assert.Equal(expected.Length, group.NumRows);
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        var descriptor = reader.FileMetaData.Schema.Column(0);
        Assert.Equal(77, descriptor.SchemaNode.FieldId);
        Assert.Equal("values.list.element", descriptor.Path.ToDotString());
        Assert.Equal(typeof(int?[]), descriptor.GetSystemTypes(LogicalTypeFactory.Default, null, true).Item3);
        var actual = reader.RowGroup(0).Column(0).LogicalReader<int?[]>();
        AssertRows(expected.AsSpan(0, 2).ToArray(), actual.ReadAll(2));
        AssertRows(expected.AsSpan(2).ToArray(), actual.ReadAll(20));
        Assert.False(actual.HasNext);
        using var skip = reader.RowGroup(0).Column(0).LogicalReader<int?[]>();
        Assert.Equal(3, skip.Skip(3));
        AssertRows(expected.AsSpan(3).ToArray(), skip.ReadAll(20));

        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(stream.ToArray()));
        using var reference = new ParquetSharp.ParquetFileReader(input);
        using var referenceGroup = reference.RowGroup(0);
        AssertRows(expected, referenceGroup.Column(0).LogicalReader<int?[]>().ReadAll(expected.Length));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MapsUseIndependentKeyAndValueArrays(bool referenceWrites)
    {
        var keys = new string[]?[] { null, Array.Empty<string>(), new[] { "a", "b" }, new[] { "c" } };
        var values = new int?[]?[] { null, Array.Empty<int?>(), new int?[] { null, 2 }, new int?[] { 3 } };
        using var stream = new MemoryStream();
        if (referenceWrites)
        {
            using var schema = ReferenceMapSchema();
            using var writer = new ParquetSharp.ParquetFileWriter(stream, schema,
                new ParquetSharp.WriterPropertiesBuilder().Build(), leaveOpen: true);
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<string[]>().WriteBatch(keys!);
            group.NextColumn().LogicalWriter<int?[]>().WriteBatch(values!);
            writer.Close();
        }
        else
        {
            using var schema = MapSchema();
            using var writer = new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true);
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<string[]>(bufferLength: 1).WriteBatch(keys!);
            group.NextColumn().LogicalWriter<int?[]>(bufferLength: 1).WriteBatch(values!);
            Assert.Equal(keys.Length, group.NumRows);
            writer.Close();
        }
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        AssertRows(keys, reader.RowGroup(0).Column(0).LogicalReader<string[]>().ReadAll(keys.Length));
        AssertRows(values, reader.RowGroup(0).Column(1).LogicalReader<int?[]>().ReadAll(values.Length));
        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(stream.ToArray()));
        using var reference = new ParquetSharp.ParquetFileReader(input);
        using var referenceGroup = reference.RowGroup(0);
        AssertRows(keys, referenceGroup.Column(0).LogicalReader<string[]>().ReadAll(keys.Length));
        AssertRows(values, referenceGroup.Column(1).LogicalReader<int?[]>().ReadAll(values.Length));
    }

    [Fact]
    public void PhysicalListsPreserveDefinitionAndRepetitionLevels()
    {
        using var stream = new MemoryStream();
        using var schema = ListSchema();
        using (var writer = new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            var column = new PhysicalWriterVisitor();
            var physical = group.NextColumn().Apply(column);
            physical.WriteBatch(7, new short[] { 0, 1, 2, 3, 2, 3, 3 },
                new short[] { 0, 0, 0, 0, 1, 1, 0 }, new[] { 10, 30, 40 });
            Assert.Equal(5, physical.RowWritten);
            writer.Close();
        }
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        var physicalReader = Assert.IsType<ColumnReader<int>>(reader.RowGroup(0).Column(0));
        var definitions = new short[7];
        var repetitions = new short[7];
        var values = new int[7];
        Assert.Equal(7, physicalReader.ReadBatch(7, definitions, repetitions, values, out var count));
        Assert.Equal(3, count);
        Assert.Equal(new short[] { 0, 1, 2, 3, 2, 3, 3 }, definitions);
        Assert.Equal(new short[] { 0, 0, 0, 0, 1, 1, 0 }, repetitions);
        Assert.Equal(new[] { 10, 30, 40 }, values.AsSpan(0, 3).ToArray());
    }

    [Fact]
    public void RequiredListsCountRowsNotElementsAcrossPagesAndRowGroups()
    {
        using var schema = new GroupNode("schema", Repetition.Required, new Node[]
        {
            new GroupNode("values", Repetition.Required, new Node[]
            {
                new GroupNode("list", Repetition.Repeated, new[] { new Column<int>("element").CreateSchemaNode() })
            }, LogicalType.List())
        });
        var values = new[] { Enumerable.Range(0, 4097).ToArray(), Array.Empty<int>() };
        using var properties = new WriterPropertiesBuilder().MaxRowGroupLength(2).DataPagesize(128).WriteBatchSize(16).Build();
        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, schema, properties, leaveOpen: true))
        {
            for (var rowGroup = 0; rowGroup < 2; ++rowGroup)
            {
                using var group = writer.AppendRowGroup();
                var logical = Assert.IsType<LogicalColumnWriter<int[]>>(group.NextColumn().LogicalWriter(bufferLength: 1));
                logical.WriteBatch(values);
                Assert.Equal(2, group.NumRows);
            }
            writer.Close();
        }
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(stream.ToArray()));
        using var reference = new ParquetSharp.ParquetFileReader(input);
        Assert.Equal(2, reader.FileMetaData.NumRowGroups);
        for (var rowGroup = 0; rowGroup < 2; ++rowGroup)
        {
            AssertRows(values, reader.RowGroup(rowGroup).Column(0).LogicalReader<int[]>().ToArray());
            using var group = reference.RowGroup(rowGroup);
            AssertRows(values, group.Column(0).LogicalReader<int[]>().ReadAll(2));
        }
    }

    [Fact]
    public void EncryptedCollectionsRoundTripViaLogicalAndPhysicalReaders()
    {
        var footerKey = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
        var listKey = Enumerable.Range(17, 16).Select(i => (byte)i).ToArray();
        var mapKeyKey = Enumerable.Range(33, 16).Select(i => (byte)i).ToArray();
        var mapValueKey = Enumerable.Range(49, 16).Select(i => (byte)i).ToArray();
        var structListKey = Enumerable.Range(65, 16).Select(i => (byte)i).ToArray();
        var nestedListKey = Enumerable.Range(81, 16).Select(i => (byte)i).ToArray();

        using var listSchema = ListSchema();
        using var mapSchema = MapSchema();
        using var schema = new GroupNode("schema", Repetition.Required, new Node[]
        {
            listSchema.Field(0).DeepClone(),
            mapSchema.Field(0).DeepClone(),
            new GroupNode("structs", Repetition.Optional, new Node[]
            {
                new GroupNode("list", Repetition.Repeated, new Node[]
                {
                    new GroupNode("element", Repetition.Optional, new[] { new Column<int?>("item").CreateSchemaNode() })
                })
            }, LogicalType.List()),
            new GroupNode("nested", Repetition.Optional, new Node[]
            {
                new GroupNode("list", Repetition.Repeated, new[] { listSchema.Field(0).DeepClone() })
            }, LogicalType.List())
        });

        var expectedList = new int?[]?[]
        {
            null,
            Array.Empty<int?>(),
            new int?[] { 10, null, 30 },
            new int?[] { -5 }
        };
        var expectedMapKeys = new string[]?[]
        {
            null,
            Array.Empty<string>(),
            new[] { "k1", "k2" },
            new[] { "k3" }
        };
        var expectedMapValues = new int?[]?[]
        {
            null,
            Array.Empty<int?>(),
            new int?[] { null, 200 },
            new int?[] { 300 }
        };
        var expectedStructs = new Nested<int?>?[]?[]
        {
            null,
            Array.Empty<Nested<int?>?>(),
            new Nested<int?>?[] { null, new(null), new(42) },
            new Nested<int?>?[] { new(99) }
        };
        var expectedNestedList = new int?[]?[]?[]
        {
            null,
            Array.Empty<int?[]>(),
            new int?[]?[] { null, Array.Empty<int?>(), new int?[] { 1, null, 2 } },
            new int?[]?[] { new int?[] { 7 } }
        };

        using var encryption = new FileEncryptionPropertiesBuilder(footerKey)
            .EncryptedColumns(new[]
            {
                new ColumnEncryptionPropertiesBuilder("values.list.element").Key(listKey).Build(),
                new ColumnEncryptionPropertiesBuilder("map.key_value.key").Key(mapKeyKey).Build(),
                new ColumnEncryptionPropertiesBuilder("map.key_value.value").Key(mapValueKey).Build(),
                new ColumnEncryptionPropertiesBuilder("structs.list.element.item").Key(structListKey).Build(),
                new ColumnEncryptionPropertiesBuilder("nested.list.values.list.element").Key(nestedListKey).Build()
            })
            .Build();
        using var writerProperties = new WriterPropertiesBuilder().Encryption(encryption).Build();
        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, schema, writerProperties, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int?[]>().WriteBatch(expectedList!);
            group.NextColumn().LogicalWriter<string[]>().WriteBatch(expectedMapKeys!);
            group.NextColumn().LogicalWriter<int?[]>().WriteBatch(expectedMapValues!);
            group.NextColumn().LogicalWriter<Nested<int?>?[]>().WriteBatch(expectedStructs!);
            group.NextColumn().LogicalWriter<int?[][]>().WriteBatch(expectedNestedList!);
            Assert.Equal(expectedList.Length, group.NumRows);
            writer.Close();
        }

        var bytes = stream.ToArray();

        // Full decryption of all columns via logical and physical readers
        using var fullDecryption = new FileDecryptionPropertiesBuilder()
            .FooterKey(footerKey)
            .ColumnKeys(new[]
            {
                new ColumnDecryptionPropertiesBuilder("values.list.element").Key(listKey).Build(),
                new ColumnDecryptionPropertiesBuilder("map.key_value.key").Key(mapKeyKey).Build(),
                new ColumnDecryptionPropertiesBuilder("map.key_value.value").Key(mapValueKey).Build(),
                new ColumnDecryptionPropertiesBuilder("structs.list.element.item").Key(structListKey).Build(),
                new ColumnDecryptionPropertiesBuilder("nested.list.values.list.element").Key(nestedListKey).Build()
            })
            .Build();
        using var readerProperties = new ReaderProperties { FileDecryptionProperties = fullDecryption };
        using var reader = new ParquetFileReader(new MemoryStream(bytes), readerProperties);
        using var rowGroup = reader.RowGroup(0);

        AssertRows(expectedList, rowGroup.Column(0).LogicalReader<int?[]>().ReadAll(expectedList.Length));
        AssertRows(expectedMapKeys, rowGroup.Column(1).LogicalReader<string[]>().ReadAll(expectedMapKeys.Length));
        AssertRows(expectedMapValues, rowGroup.Column(2).LogicalReader<int?[]>().ReadAll(expectedMapValues.Length));
        AssertRows(expectedStructs, rowGroup.Column(3).LogicalReader<Nested<int?>?[]>().ReadAll(expectedStructs.Length));
        var actualNested = rowGroup.Column(4).LogicalReader<int?[][]>().ReadAll(expectedNestedList.Length);
        for (var r = 0; r < expectedNestedList.Length; ++r)
        {
            if (expectedNestedList[r] == null) Assert.Null(actualNested[r]);
            else AssertRows(expectedNestedList[r]!, actualNested[r]);
        }

        // Physical ColumnReader level verification on encrypted LIST column
        using var physicalCol0 = Assert.IsType<ColumnReader<int>>(rowGroup.Column(0));
        var defLevels = new short[6];
        var repLevels = new short[6];
        var physValues = new int[6];
        Assert.Equal(6, physicalCol0.ReadBatch(6, defLevels, repLevels, physValues, out var valuesRead));
        Assert.Equal(3, valuesRead);
        Assert.Equal(new short[] { 0, 1, 3, 2, 3, 3 }, defLevels);
        Assert.Equal(new short[] { 0, 0, 0, 1, 1, 0 }, repLevels);
        Assert.Equal(new[] { 10, 30, -5 }, physValues.AsSpan(0, (int)valuesRead).ToArray());

        // Single-column MAP value decryption without sibling MAP key decryption key
        using var mapValOnlyDecryption = new FileDecryptionPropertiesBuilder()
            .FooterKey(footerKey)
            .ColumnKeys(new[]
            {
                new ColumnDecryptionPropertiesBuilder("map.key_value.value").Key(mapValueKey).Build()
            })
            .Build();
        using var mapValOnlyProps = new ReaderProperties { FileDecryptionProperties = mapValOnlyDecryption };
        using var mapValReader = new ParquetFileReader(new MemoryStream(bytes), mapValOnlyProps);
        AssertRows(expectedMapValues, mapValReader.RowGroup(0).Column(2).LogicalReader<int?[]>().ReadAll(expectedMapValues.Length));
    }

    [Fact]
    public void LegacyListsAndInvalidMapsAreRejectedBeforeOutput()
    {
        using var legacy = new GroupNode("schema", Repetition.Required, new Node[]
        {
            new GroupNode("values", Repetition.Optional, new Node[]
            {
                new PrimitiveNode("element", Repetition.Repeated, LogicalType.None(), PhysicalType.Int32)
            }, LogicalType.List())
        });
        using var badMap = new GroupNode("schema", Repetition.Required, new Node[]
        {
            new GroupNode("map", Repetition.Optional, new Node[]
            {
                new GroupNode("key_value", Repetition.Repeated, new Node[]
                {
                    new Column<int?>("key").CreateSchemaNode(), new Column<int?>("value").CreateSchemaNode()
                })
            }, LogicalType.Map())
        });
        foreach (var schema in new[] { legacy, badMap })
        {
            using var stream = new MemoryStream();
            Assert.Throws<NotSupportedException>(() =>
                new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true));
            Assert.Equal(0, stream.Length);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ListsOfOptionalStructsPreserveAllNullStates(bool referenceWrites)
    {
        var values = new Nested<int?>?[]?[]
        {
                null, Array.Empty<Nested<int?>?>(),
                new Nested<int?>?[] { null, new(null), new(7), null },
                new Nested<int?>?[] { new(9) }
        };
        var referenceValues = new ParquetSharp.Nested<int?>?[]?[values.Length];
        for (var row = 0; row < values.Length; ++row)
        {
            if (values[row] is not { } items) continue;
            referenceValues[row] = new ParquetSharp.Nested<int?>?[items.Length];
            for (var item = 0; item < items.Length; ++item)
                if (items[item] is { } present) referenceValues[row]![item] = new(present.Value);
        }
        using var stream = new MemoryStream();
        if (referenceWrites)
        {
            using var schema = new ParquetSharp.Schema.GroupNode("schema", ParquetSharp.Repetition.Required,
                new ParquetSharp.Schema.Node[]
                {
                        new ParquetSharp.Schema.GroupNode("values", ParquetSharp.Repetition.Optional,
                            new ParquetSharp.Schema.Node[]
                            {
                                new ParquetSharp.Schema.GroupNode("list", ParquetSharp.Repetition.Repeated,
                                    new ParquetSharp.Schema.Node[]
                                    {
                                        new ParquetSharp.Schema.GroupNode("element", ParquetSharp.Repetition.Optional,
                                            new ParquetSharp.Schema.Node[]
                                            {
                                                new ParquetSharp.Schema.PrimitiveNode("value", ParquetSharp.Repetition.Optional,
                                                    ParquetSharp.LogicalType.None(), ParquetSharp.PhysicalType.Int32)
                                            })
                                    })
                            }, ParquetSharp.LogicalType.List())
                });
            using var writer = new ParquetSharp.ParquetFileWriter(stream, schema,
                new ParquetSharp.WriterPropertiesBuilder().Build(), leaveOpen: true);
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<ParquetSharp.Nested<int?>?[]>(bufferLength: 1).WriteBatch(referenceValues!);
            writer.Close();
        }
        else
        {
            using var schema = new GroupNode("schema", Repetition.Required, new Node[]
            {
                    new GroupNode("values", Repetition.Optional, new Node[]
                    {
                        new GroupNode("list", Repetition.Repeated, new Node[]
                        {
                            new GroupNode("element", Repetition.Optional, new[] { new Column<int?>("value").CreateSchemaNode() })
                        })
                    }, LogicalType.List())
            });
            using var writer = new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true);
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<Nested<int?>?[]>(bufferLength: 1).WriteBatch(values!);
            writer.Close();
        }
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        var descriptor = reader.FileMetaData.Schema.Column(0);
        Assert.Equal(typeof(Nested<int?>?[]), descriptor.GetSystemTypes(LogicalTypeFactory.Default, null, true).Item3);
        AssertRows(values, reader.RowGroup(0).Column(0).LogicalReader<Nested<int?>?[]>().ReadAll(values.Length));
        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(stream.ToArray()));
        using var reference = new ParquetSharp.ParquetFileReader(input);
        using var referenceGroup = reference.RowGroup(0);
        AssertRows(referenceValues, referenceGroup.Column(0)
            .LogicalReader<ParquetSharp.Nested<int?>?[]>().ReadAll(values.Length));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedListsPreserveNullEmptyAndMultipleRepetitionDepths(bool referenceWrites)
    {
        var values = new int?[]?[]?[]
        {
                null, Array.Empty<int?[]>(),
                new int?[]?[] { null, Array.Empty<int?>(), new int?[] { 1, null, 3 }, null },
                new int?[]?[] { new int?[] { -1 }, Array.Empty<int?>() }
        };
        using var stream = new MemoryStream();
        if (referenceWrites)
        {
            using var inner = ReferenceListSchema();
            using var innerList = inner.Field(0).DeepClone();
            using var schema = new ParquetSharp.Schema.GroupNode("schema", ParquetSharp.Repetition.Required,
                new ParquetSharp.Schema.Node[]
                {
                        new ParquetSharp.Schema.GroupNode("outer", ParquetSharp.Repetition.Optional, new ParquetSharp.Schema.Node[]
                        {
                            new ParquetSharp.Schema.GroupNode("list", ParquetSharp.Repetition.Repeated,
                                new[] { innerList })
                        }, ParquetSharp.LogicalType.List())
                });
            using var writer = new ParquetSharp.ParquetFileWriter(stream, schema,
                new ParquetSharp.WriterPropertiesBuilder().Build(), leaveOpen: true);
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int?[][]>(bufferLength: 2).WriteBatch(values!);
            writer.Close();
        }
        else
        {
            using var inner = ListSchema();
            using var schema = new GroupNode("schema", Repetition.Required, new Node[]
            {
                    new GroupNode("outer", Repetition.Optional, new Node[]
                    {
                        new GroupNode("list", Repetition.Repeated, new[] { inner.Field(0).DeepClone() })
                    }, LogicalType.List())
            });
            using var writer = new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true);
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int?[][]>(bufferLength: 2).WriteBatch(values!);
            writer.Close();
        }
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        Assert.Equal(2, reader.FileMetaData.Schema.Column(0).MaxRepetitionLevel);
        var actual = reader.RowGroup(0).Column(0).LogicalReader<int?[][]>().ReadAll(values.Length);
        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(stream.ToArray()));
        using var reference = new ParquetSharp.ParquetFileReader(input);
        using var referenceGroup = reference.RowGroup(0);
        var referenceActual = referenceGroup.Column(0).LogicalReader<int?[][]>().ReadAll(values.Length);
        for (var row = 0; row < values.Length; ++row)
        {
            if (values[row] == null)
            {
                Assert.Null(actual[row]);
                Assert.Null(referenceActual[row]);
            }
            else
            {
                AssertRows(values[row]!, actual[row]);
                AssertRows(values[row]!, referenceActual[row]);
            }
        }
    }

    private static void AssertRows<T>(T[]?[] expected, T[]?[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var index = 0; index < expected.Length; ++index) Assert.Equal(expected[index], actual[index]);
    }

    private static GroupNode ListSchema() => new("schema", Repetition.Required, new Node[]
    {
        new GroupNode("values", Repetition.Optional, new Node[]
        {
            new GroupNode("list", Repetition.Repeated, new Node[]
            {
                new PrimitiveNode("element", Repetition.Optional, LogicalType.None(), PhysicalType.Int32, fieldId: 77)
            })
        }, LogicalType.List())
    });

    private static GroupNode MapSchema() => new("schema", Repetition.Required, new Node[]
    {
        new GroupNode("map", Repetition.Optional, new Node[]
        {
            new GroupNode("key_value", Repetition.Repeated, new Node[]
            {
                new PrimitiveNode("key", Repetition.Required, LogicalType.String(), PhysicalType.ByteArray),
                new Column<int?>("value").CreateSchemaNode()
            })
        }, LogicalType.Map())
    });

    private static ParquetSharp.Schema.GroupNode ReferenceListSchema() => new("schema", ParquetSharp.Repetition.Required,
        new ParquetSharp.Schema.Node[]
        {
            new ParquetSharp.Schema.GroupNode("values", ParquetSharp.Repetition.Optional, new ParquetSharp.Schema.Node[]
            {
                new ParquetSharp.Schema.GroupNode("list", ParquetSharp.Repetition.Repeated, new ParquetSharp.Schema.Node[]
                {
                    new ParquetSharp.Schema.PrimitiveNode("element", ParquetSharp.Repetition.Optional,
                        ParquetSharp.LogicalType.None(), ParquetSharp.PhysicalType.Int32, 0, 77)
                })
            }, ParquetSharp.LogicalType.List())
        });

    private static ParquetSharp.Schema.GroupNode ReferenceMapSchema() => new("schema", ParquetSharp.Repetition.Required,
        new ParquetSharp.Schema.Node[]
        {
            new ParquetSharp.Schema.GroupNode("map", ParquetSharp.Repetition.Optional, new ParquetSharp.Schema.Node[]
            {
                new ParquetSharp.Schema.GroupNode("key_value", ParquetSharp.Repetition.Repeated, new ParquetSharp.Schema.Node[]
                {
                    new ParquetSharp.Schema.PrimitiveNode("key", ParquetSharp.Repetition.Required,
                        ParquetSharp.LogicalType.String(), ParquetSharp.PhysicalType.ByteArray),
                    new ParquetSharp.Schema.PrimitiveNode("value", ParquetSharp.Repetition.Optional,
                        ParquetSharp.LogicalType.None(), ParquetSharp.PhysicalType.Int32)
                })
            }, ParquetSharp.LogicalType.Map())
        });

    private sealed class PhysicalWriterVisitor : IColumnWriterVisitor<ColumnWriter<int>>
    {
        public ColumnWriter<int> OnColumnWriter<TValue>(ColumnWriter<TValue> writer) => Assert.IsType<ColumnWriter<int>>(writer);
    }
}
