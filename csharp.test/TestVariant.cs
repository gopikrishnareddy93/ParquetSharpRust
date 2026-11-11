using System;
using System.IO;
using System.Text.Json.Nodes;
using ParquetSharpRust.Schema;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestVariant
{
    [Fact]
    public void VariantValue_JsonAndBinaryRoundTrip_AndValidation()
    {
        var samples = new[]
        {
            "null",
            "true",
            "false",
            "42",
            "-9876543210",
            "3.14159",
            "\"hello variant\"",
            "[1, \"two\", false, null, {\"nested\": 99}]",
            "{\"a\": 1, \"b\": \"text\", \"c\": [true, false], \"d\": {\"inner\": null}}"
        };

        foreach (var sample in samples)
        {
            var variant = VariantValue.FromJson(sample);
            Assert.NotEmpty(variant.Metadata);
            Assert.NotEmpty(variant.Value);

            var reconstructed = new VariantValue(variant.Metadata, variant.Value);
            Assert.Equal(variant, reconstructed);
            Assert.True(variant == reconstructed);
            Assert.False(variant != reconstructed);
            Assert.Equal(variant.GetHashCode(), reconstructed.GetHashCode());

            var spanReconstructed = new VariantValue(variant.MetadataMemory.Span, variant.ValueMemory.Span);
            Assert.Equal(variant, spanReconstructed);

            AssertJsonEquals(sample, reconstructed.ToJson());
        }

        // Defensive copy verification
        var v = VariantValue.FromJson("{\"key\":\"value\"}");
        var metaCopy = v.Metadata;
        metaCopy[0] ^= 0xFF;
        Assert.NotEqual(metaCopy[0], v.Metadata[0]);

        Assert.Throws<ArgumentNullException>(() => VariantValue.FromJson(null!));
        Assert.Throws<ArgumentNullException>(() => new VariantValue(null!, new byte[] { 1 }));
        Assert.Throws<ArgumentNullException>(() => new VariantValue(new byte[] { 1 }, null!));
        Assert.Throws<ArgumentException>(() => VariantValue.FromJson(""));
        Assert.Throws<ArgumentException>(() => VariantValue.FromJson("{invalid_json"));
        Assert.Throws<ArgumentException>(() => new VariantValue(Array.Empty<byte>(), new byte[] { 0xFF }));

        VariantValue uninitialized = default;
        Assert.Equal(string.Empty, uninitialized.ToString());
        Assert.Throws<InvalidOperationException>(() => uninitialized.ToJson());
    }

    [Fact]
    public void NonShreddedVariant_ParquetSharpInteroperability_AndLowLevelColumnAccess()
    {
        using var variantGroup = VariantValue.CreateSchemaNode("v", Repetition.Optional, fieldId: 11);
        using var schema = new GroupNode("schema", Repetition.Required, new Node[]
        {
            new PrimitiveNode("id", Repetition.Required, LogicalType.Int(32, true), PhysicalType.Int32),
            variantGroup
        });

        var v0 = VariantValue.FromJson("{\"user\":\"alice\",\"score\":100}");
        var v2 = VariantValue.FromJson("[10, 20, \"thirty\"]");
        var rows = new VariantValue?[] { v0, null, v2 };

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            var groupNode = Assert.IsType<GroupNode>(writer.Schema.GroupNode.Field(1));
            var logical = Assert.IsType<VariantLogicalType>(groupNode.LogicalType);
            Assert.Equal(1, logical.SpecificationVersion);
            Assert.Equal(ConvertedType.None, groupNode.ConvertedType);

            using var rg = writer.AppendRowGroup();
            rg.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 2, 3 });
            rg.WriteVariant(rows);
            Assert.Equal(3, rg.NumRows);
            writer.Close();
        }

        var bytes = stream.ToArray();

        // Read with ParquetSharpRust
        using (var reader = new ParquetFileReader(new MemoryStream(bytes)))
        {
            var groupNode = Assert.IsType<GroupNode>(reader.FileMetaData.Schema.GroupNode.Field(1));
            var logical = Assert.IsType<VariantLogicalType>(groupNode.LogicalType);
            Assert.Equal(1, logical.SpecificationVersion);
            Assert.Equal(11, groupNode.FieldId);

            using var rg = reader.RowGroup(0);
            Assert.Equal(new[] { 1, 2, 3 }, rg.Column(0).LogicalReader<int>().ReadAll(3));

            var byName = rg.ReadVariant("v");
            var byFieldIndex = rg.ReadVariant(1);
            var byNode = rg.ReadVariant(groupNode);

            Assert.Equal(3, byName.Length);
            Assert.Equal(byName, byFieldIndex);
            Assert.Equal(byName, byNode);
            Assert.Null(byName[1]);
            AssertJsonEquals("{\"user\":\"alice\",\"score\":100}", byName[0]!.Value.ToJson());
            AssertJsonEquals("[10, 20, \"thirty\"]", byName[2]!.Value.ToJson());

            // Also verify direct low-level column reader access to metadata and value leaves
            var metaLeaves = rg.Column(1).LogicalReader<byte[]?>().ReadAll(3);
            var valLeaves = rg.Column(2).LogicalReader<byte[]?>().ReadAll(3);
            Assert.NotNull(metaLeaves[0]);
            Assert.Null(metaLeaves[1]);
            Assert.NotNull(metaLeaves[2]);
            Assert.Equal(v0, new VariantValue(metaLeaves[0]!, valLeaves[0]!));
            Assert.Equal(v2, new VariantValue(metaLeaves[2]!, valLeaves[2]!));
        }

        // Read with reference ParquetSharp (physical column reader + verify Arrow C++ sees Variant logical type)
        using (var access = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(bytes)))
        using (var refReader = new ParquetSharp.ParquetFileReader(access))
        {
            var refGroup = Assert.IsType<ParquetSharp.Schema.GroupNode>(refReader.FileMetaData.Schema.GroupNode.Field(1));
            Assert.Equal(ParquetSharp.Schema.ConvertedType.None, refGroup.ConvertedType);

            using var refRg = refReader.RowGroup(0);
            using var refMetaCol = (ParquetSharp.ColumnReader<ParquetSharp.ByteArray>)refRg.Column(1);
            using var refValCol = (ParquetSharp.ColumnReader<ParquetSharp.ByteArray>)refRg.Column(2);
            var defLevelsMeta = new short[3];
            var defLevelsVal = new short[3];
            var metaValues = new ParquetSharp.ByteArray[3];
            var valValues = new ParquetSharp.ByteArray[3];
            var metaRead = refMetaCol.ReadBatch(3, defLevelsMeta, null, metaValues, out var metaValuesRead);
            var valRead = refValCol.ReadBatch(3, defLevelsVal, null, valValues, out var valValuesRead);
            Assert.Equal(3, metaRead);
            Assert.Equal(3, valRead);
            Assert.Equal(2, metaValuesRead);
            Assert.Equal(2, valValuesRead);
            Assert.Equal(new short[] { 1, 0, 1 }, defLevelsMeta);
            Assert.Equal(new short[] { 1, 0, 1 }, defLevelsVal);
            Assert.Equal(v0, new VariantValue(ParquetSharp.LogicalRead.ToByteArray(metaValues[0]), ParquetSharp.LogicalRead.ToByteArray(valValues[0])));
            Assert.Equal(v2, new VariantValue(ParquetSharp.LogicalRead.ToByteArray(metaValues[1]), ParquetSharp.LogicalRead.ToByteArray(valValues[1])));
        }

        // Write with manual GroupNode and low-level column writers and read back with ParquetSharpRust.ReadVariant
        using var manualStream = new MemoryStream();
        using var manualSchema = new GroupNode("schema", Repetition.Required, new Node[]
        {
            new GroupNode("v", Repetition.Required, new Node[]
            {
                new PrimitiveNode("metadata", Repetition.Required, LogicalType.None(), PhysicalType.ByteArray),
                new PrimitiveNode("value", Repetition.Required, LogicalType.None(), PhysicalType.ByteArray)
            }, LogicalType.Variant(1))
        });
        using (var manualWriter = new ParquetFileWriter(manualStream, manualSchema, new WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            using var manualRg = manualWriter.AppendRowGroup();
            manualRg.NextColumn().LogicalWriter<byte[]>().WriteBatch(new[] { v0.Metadata, v2.Metadata });
            manualRg.NextColumn().LogicalWriter<byte[]>().WriteBatch(new[] { v0.Value, v2.Value });
            manualWriter.Close();
        }

        using (var ourReader = new ParquetFileReader(new MemoryStream(manualStream.ToArray())))
        {
            var readBack = ourReader.RowGroup(0).ReadVariant("v");
            Assert.Equal(2, readBack.Length);
            AssertJsonEquals("{\"user\":\"alice\",\"score\":100}", readBack[0]!.Value.ToJson());
            AssertJsonEquals("[10, 20, \"thirty\"]", readBack[1]!.Value.ToJson());
        }
    }

    [Fact]
    public void ShreddedScalarVariant_WriteAndRead_VerifiesTypedValueAndFallbackValue()
    {
        using var typedInt64 = new PrimitiveNode("typed_value", Repetition.Optional, LogicalType.Int(64, true), PhysicalType.Int64);
        using var shreddedGroup = VariantValue.CreateShreddedSchemaNode(
            "v", typedInt64, includeValueColumn: true, Repetition.Optional);
        using var schema = new GroupNode("schema", Repetition.Required, new Node[] { shreddedGroup });

        var inputs = new VariantValue?[]
        {
            VariantValue.FromJson("12345"),
            VariantValue.FromJson("\"not_an_integer\""),
            null,
            VariantValue.FromJson("-9999999999"),
            VariantValue.FromJson("{\"nested\":true}")
        };

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.WriteVariant(inputs);
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        using var rgReader = reader.RowGroup(0);

        // Verify physical shredding into typed_value (column 2) and fallback value (column 1)
        var fallbackValues = rgReader.Column(1).LogicalReader<byte[]?>().ReadAll(inputs.Length);
        var typedValues = rgReader.Column(2).LogicalReader<long?>().ReadAll(inputs.Length);

        // Row 0 ("12345") was shredded into typed_value, so fallback value is null
        Assert.Null(fallbackValues[0]);
        Assert.Equal(12345L, typedValues[0]);

        // Row 1 ("\"not_an_integer\"") could not be shredded as INT64, so fallback value is non-null and typed_value is null
        Assert.NotNull(fallbackValues[1]);
        Assert.Null(typedValues[1]);

        // Row 2 (null) has both null
        Assert.Null(fallbackValues[2]);
        Assert.Null(typedValues[2]);

        // Row 3 ("-9999999999") was shredded into typed_value
        Assert.Null(fallbackValues[3]);
        Assert.Equal(-9999999999L, typedValues[3]);

        // Row 4 ("{\"nested\":true}") fell back to value
        Assert.NotNull(fallbackValues[4]);
        Assert.Null(typedValues[4]);

        // Verify ReadVariant unshreds all rows back seamlessly
        var unshredded = rgReader.ReadVariant("v");
        Assert.Equal(inputs.Length, unshredded.Length);
        AssertJsonEquals("12345", unshredded[0]!.Value.ToJson());
        AssertJsonEquals("\"not_an_integer\"", unshredded[1]!.Value.ToJson());
        Assert.Null(unshredded[2]);
        AssertJsonEquals("-9999999999", unshredded[3]!.Value.ToJson());
        AssertJsonEquals("{\"nested\":true}", unshredded[4]!.Value.ToJson());
    }

    [Fact]
    public void ShreddedObjectVariant_PartialAndUntypedFields_RoundTrip()
    {
        using var fieldATyped = new PrimitiveNode("typed_value", Repetition.Optional, LogicalType.Int(64, true), PhysicalType.Int64);
        using var fieldBTyped = new PrimitiveNode("typed_value", Repetition.Optional, LogicalType.String(), PhysicalType.ByteArray);
        using var fieldA = VariantValue.CreateShreddedFieldNode("a", fieldATyped, includeValueColumn: true);
        using var fieldB = VariantValue.CreateShreddedFieldNode("b", fieldBTyped, includeValueColumn: true);
        using var fieldUntypedC = VariantValue.CreateShreddedFieldNode("c", typedValue: null, includeValueColumn: true);
        using var objectTypedValue = VariantValue.CreateShreddedObjectTypedValueNode(new[] { fieldA, fieldB, fieldUntypedC });
        using var variantGroup = VariantValue.CreateShreddedSchemaNode("v", objectTypedValue, includeValueColumn: true, Repetition.Optional);
        using var schema = new GroupNode("schema", Repetition.Required, new Node[] { variantGroup });

        var jsonRows = new string?[]
        {
            "{\"a\": 42, \"b\": \"hello\", \"c\": true, \"extra\": [1, 2, 3]}",
            "{\"a\": \"wrong_type_for_a\", \"b\": \"world\", \"c\": {\"sub\": 99}}",
            "\"scalar_top_level_value\"",
            null,
            "{}"
        };

        var variantRows = new VariantValue?[jsonRows.Length];
        for (var i = 0; i < jsonRows.Length; ++i)
        {
            if (jsonRows[i] != null)
                variantRows[i] = VariantValue.FromJson(jsonRows[i]!);
        }

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.WriteVariant(variantRows);
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        using var rgReader = reader.RowGroup(0);

        // Verify shredded leaf columns for 'a.typed_value' and 'b.typed_value'
        var aTypedIdx = reader.FileMetaData.Schema.ColumnIndex("v.typed_value.a.typed_value");
        var bTypedIdx = reader.FileMetaData.Schema.ColumnIndex("v.typed_value.b.typed_value");
        Assert.Equal(new long?[] { 42L, null, null, null, null }, rgReader.Column(aTypedIdx).LogicalReader<long?>().ReadAll(jsonRows.Length));
        Assert.Equal(new string?[] { "hello", "world", null, null, null }, rgReader.Column(bTypedIdx).LogicalReader<string?>().ReadAll(jsonRows.Length));

        // Verify full unshredding reconstructs every JSON row
        var actual = rgReader.ReadVariant("v");
        Assert.Equal(jsonRows.Length, actual.Length);
        for (var i = 0; i < jsonRows.Length; ++i)
        {
            if (jsonRows[i] == null)
            {
                Assert.Null(actual[i]);
            }
            else
            {
                Assert.NotNull(actual[i]);
                AssertJsonEquals(jsonRows[i]!, actual[i]!.Value.ToJson());
            }
        }
    }

    [Fact]
    public void ShreddedArrayVariant_ListTypedValue_RoundTrip()
    {
        using var elementTyped = new PrimitiveNode("typed_value", Repetition.Optional, LogicalType.Int(64, true), PhysicalType.Int64);
        using var arrayTypedValue = VariantValue.CreateShreddedArrayTypedValueNode(elementTyped, includeElementValueColumn: true);
        using var variantGroup = VariantValue.CreateShreddedSchemaNode("v", arrayTypedValue, includeValueColumn: true, Repetition.Optional);
        using var schema = new GroupNode("schema", Repetition.Required, new Node[] { variantGroup });

        var jsonRows = new string?[]
        {
            "[10, 20, 30]",
            "[1, \"two\", 3]",
            "{\"not\": \"an_array\"}",
            null,
            "[]"
        };

        var variantRows = new VariantValue?[jsonRows.Length];
        for (var i = 0; i < jsonRows.Length; ++i)
        {
            if (jsonRows[i] != null)
                variantRows[i] = VariantValue.FromJson(jsonRows[i]!);
        }

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, schema, new WriterPropertiesBuilder().Build(), leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.WriteVariant(variantRows);
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        var actual = reader.RowGroup(0).ReadVariant("v");
        Assert.Equal(jsonRows.Length, actual.Length);
        for (var i = 0; i < jsonRows.Length; ++i)
        {
            if (jsonRows[i] == null)
            {
                Assert.Null(actual[i]);
            }
            else
            {
                Assert.NotNull(actual[i]);
                AssertJsonEquals(jsonRows[i]!, actual[i]!.Value.ToJson());
            }
        }
    }

    [Fact]
    public void EncryptedVariant_NonShreddedAndShredded_RoundTrip()
    {
        var key = new byte[16];
        Array.Fill(key, (byte)0x5A);

        using var typedInt = new PrimitiveNode("typed_value", Repetition.Optional, LogicalType.Int(64, true), PhysicalType.Int64);
        using var shreddedGroup = VariantValue.CreateShreddedSchemaNode("shredded", typedInt, includeValueColumn: true, Repetition.Required);
        using var plainGroup = VariantValue.CreateSchemaNode("plain", Repetition.Required);
        using var schema = new GroupNode("schema", Repetition.Required, new Node[] { plainGroup, shreddedGroup });

        using var encryption = new FileEncryptionPropertiesBuilder(key).Build();
        using var writerProps = new WriterPropertiesBuilder().Encryption(encryption).Build();

        var batch = new[]
        {
            VariantValue.FromJson("100"),
            VariantValue.FromJson("{\"encrypted\":\"secret\"}")
        };

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(stream, schema, writerProps, leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.WriteVariant(batch);
            rg.WriteVariant(batch);
            writer.Close();
        }

        using var decryption = new FileDecryptionPropertiesBuilder().FooterKey(key).Build();
        using var readerProps = new ReaderProperties { FileDecryptionProperties = decryption };
        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()), readerProps);
        using var rgReader = reader.RowGroup(0);

        foreach (var colName in new[] { "plain", "shredded" })
        {
            var result = rgReader.ReadVariant(colName);
            Assert.Equal(2, result.Length);
            AssertJsonEquals("100", result[0]!.Value.ToJson());
            AssertJsonEquals("{\"encrypted\":\"secret\"}", result[1]!.Value.ToJson());
        }
    }

    [Fact]
    public void InvalidVariantSchemas_AreRejected()
    {
        using var writerProps = new WriterPropertiesBuilder().Build();

        // 1. Primitive node with Variant logical type
        using var primitiveVariant = new PrimitiveNode("v", Repetition.Required, LogicalType.Variant(), PhysicalType.ByteArray);
        using var badPrimitiveRoot = new GroupNode("schema", Repetition.Required, new Node[] { primitiveVariant });
        Assert.Throws<NotSupportedException>(() => new ParquetFileWriter(new MemoryStream(), badPrimitiveRoot, writerProps));

        // 2. Repeated Variant group
        using var repeatedVariant = new GroupNode("v", Repetition.Repeated, new Node[]
        {
            new PrimitiveNode("metadata", Repetition.Required, LogicalType.None(), PhysicalType.ByteArray),
            new PrimitiveNode("value", Repetition.Required, LogicalType.None(), PhysicalType.ByteArray)
        }, LogicalType.Variant());
        using var badRepeatedRoot = new GroupNode("schema", Repetition.Required, new Node[] { repeatedVariant });
        Assert.Throws<NotSupportedException>(() => new ParquetFileWriter(new MemoryStream(), badRepeatedRoot, writerProps));

        // 3. Missing metadata field
        using var missingMeta = new GroupNode("v", Repetition.Required, new Node[]
        {
            new PrimitiveNode("value", Repetition.Required, LogicalType.None(), PhysicalType.ByteArray)
        }, LogicalType.Variant());
        using var badMissingMetaRoot = new GroupNode("schema", Repetition.Required, new Node[] { missingMeta });
        Assert.Throws<NotSupportedException>(() => new ParquetFileWriter(new MemoryStream(), badMissingMetaRoot, writerProps));

        // 4. Optional metadata field
        using var optionalMeta = new GroupNode("v", Repetition.Required, new Node[]
        {
            new PrimitiveNode("metadata", Repetition.Optional, LogicalType.None(), PhysicalType.ByteArray),
            new PrimitiveNode("value", Repetition.Required, LogicalType.None(), PhysicalType.ByteArray)
        }, LogicalType.Variant());
        using var badOptionalMetaRoot = new GroupNode("schema", Repetition.Required, new Node[] { optionalMeta });
        Assert.Throws<NotSupportedException>(() => new ParquetFileWriter(new MemoryStream(), badOptionalMetaRoot, writerProps));

        // 5. Required value when typed_value is also present
        using var bothRequired = new GroupNode("v", Repetition.Required, new Node[]
        {
            new PrimitiveNode("metadata", Repetition.Required, LogicalType.None(), PhysicalType.ByteArray),
            new PrimitiveNode("value", Repetition.Required, LogicalType.None(), PhysicalType.ByteArray),
            new PrimitiveNode("typed_value", Repetition.Optional, LogicalType.Int(64, true), PhysicalType.Int64)
        }, LogicalType.Variant());
        using var badBothRequiredRoot = new GroupNode("schema", Repetition.Required, new Node[] { bothRequired });
        Assert.Throws<NotSupportedException>(() => new ParquetFileWriter(new MemoryStream(), badBothRequiredRoot, writerProps));
    }

    private static void AssertJsonEquals(string expectedJson, string actualJson)
    {
        var expected = JsonNode.Parse(expectedJson);
        var actual = JsonNode.Parse(actualJson);
        Assert.True(
            JsonNode.DeepEquals(expected, actual),
            $"Expected JSON: {expectedJson}\nActual JSON: {actualJson}");
    }
}
