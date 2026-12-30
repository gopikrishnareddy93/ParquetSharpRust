using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Apache.Arrow;
using Apache.Arrow.Types;
using ParquetSharpRust.Arrow;
using Xunit;
using ArrowReader = ParquetSharpRust.Arrow.FileReader;
using ArrowWriter = ParquetSharpRust.Arrow.FileWriter;
using ArrowSchema = Apache.Arrow.Schema;
using ArrowTimeUnit = Apache.Arrow.Types.TimeUnit;

namespace ParquetSharpRust.Test;

public sealed class TestArrow
{
    [Fact]
    public async Task FlatScalarsRoundTripWithNullsSlicesAndIndependentReadback()
    {
        var arrays = new IArrowArray[]
        {
            new BooleanArray.Builder().Append(true).AppendNull().Append(false).Append(true).Build(),
            new Int8Array.Builder().Append(sbyte.MinValue).AppendNull().Append(sbyte.MaxValue).Append(0).Build(),
            new UInt8Array.Builder().Append(byte.MinValue).AppendNull().Append(byte.MaxValue).Append(0).Build(),
            new Int16Array.Builder().Append(short.MinValue).AppendNull().Append(short.MaxValue).Append(0).Build(),
            new UInt16Array.Builder().Append(ushort.MinValue).AppendNull().Append(ushort.MaxValue).Append(0).Build(),
            new Int32Array.Builder().Append(int.MinValue).AppendNull().Append(int.MaxValue).Append(0).Build(),
            new UInt32Array.Builder().Append(uint.MinValue).AppendNull().Append(uint.MaxValue).Append(0).Build(),
            new Int64Array.Builder().Append(long.MinValue).AppendNull().Append(long.MaxValue).Append(0).Build(),
            new UInt64Array.Builder().Append(ulong.MinValue).AppendNull().Append(ulong.MaxValue).Append(0).Build(),
            new HalfFloatArray.Builder().Append((Half)(-1.5f)).AppendNull().Append(Half.NaN).Append((Half)2.25f).Build(),
            new FloatArray.Builder().Append(float.NegativeInfinity).AppendNull().Append(float.NaN).Append(1.5f).Build(),
            new DoubleArray.Builder().Append(double.NegativeInfinity).AppendNull().Append(double.NaN).Append(1.5).Build(),
            new StringArray.Builder().Append("zero").AppendNull().Append("").Append("last").Build(),
            new BinaryArray.Builder().Append(new byte[] { 0, 255 }.AsSpan()).AppendNull().Append(ReadOnlySpan<byte>.Empty).Append(new byte[] { 5 }.AsSpan()).Build(),
            new Date32Array.Builder().Append(new DateOnly(1960, 1, 1)).AppendNull().Append(new DateOnly(1970, 1, 1)).Append(new DateOnly(2026, 10, 25)).Build(),
            new NullArray(4)
        };
        var schema = new ArrowSchema(arrays.Select((a, i) => new Field("column" + i, a.Data.DataType, true)), null);
        using var batch = new RecordBatch(schema, arrays, 4);
        using var sliced = batch.Slice(1, 3);
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, leaveOpen: true))
        {
            writer.WriteRecordBatch(sliced, chunkSize: 2);
            Action close = writer.Close;
            close();
            close();
        }
        Assert.True(output.CanWrite);
        output.Position = 0;
        using var reader = new ArrowReader(output, arrowProperties: new ArrowReaderProperties { BatchSize = 1 }, leaveOpen: true);
        Assert.Equal(2, reader.NumRowGroups);
        using var batches = reader.GetRecordBatchReader();
        var row = 1;
        RecordBatch? next;
        while ((next = await batches.ReadNextRecordBatchAsync()) != null)
        {
            using (next)
            {
                Assert.Equal(1, next.Length);
                for (var column = 0; column < arrays.Length; ++column)
                    AssertScalarEqual(arrays[column], row, next.Column(column), 0);
                ++row;
            }
        }
        Assert.Equal(4, row);
        using var referenceFile = new ParquetSharp.Arrow.FileReader(new MemoryStream(output.ToArray()));
        using var referenceBatches = referenceFile.GetRecordBatchReader();
        row = 1;
        while ((next = await referenceBatches.ReadNextRecordBatchAsync()) != null)
        {
            using (next)
                for (var index = 0; index < next.Length; ++index, ++row)
                    for (var column = 0; column < arrays.Length; ++column)
                        AssertScalarEqual(arrays[column], row, next.Column(column), index);
        }
        Assert.Equal(4, row);
    }

    [Fact]
    public async Task BufferedBatchesOwnTheirBuffersAndManifestTracksPhysicalColumns()
    {
        var schema = SimpleSchema();
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, leaveOpen: true))
        {
            writer.NewBufferedRowGroup();
            using (var batch = SimpleBatch(1, 2)) writer.WriteBufferedRecordBatch(batch);
            using (var batch = SimpleBatch(3)) writer.WriteBufferedRecordBatch(batch);
            writer.NewBufferedRowGroup();
            using (var batch = SimpleBatch(4)) writer.WriteBufferedRecordBatch(batch);
            writer.Close();
        }
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        Assert.Equal(2, reader.NumRowGroups);
        var manifest = reader.SchemaManifest;
        Assert.Single(manifest.SchemaFields);
        var field = manifest.SchemaField(0);
        Assert.Same(field, manifest.GetColumnField(0));
        Assert.Equal(0, field.ColumnIndex);
        Assert.Equal("id", field.Field.Name);
        Assert.Empty(field.Children);
        Assert.Null(manifest.GetParent(field));
        Assert.Throws<ArgumentOutOfRangeException>(() => manifest.SchemaField(1));
        var groups = new[] { 1, 0 };
        var columns = new[] { 0 };
        using var selected = reader.GetRecordBatchReader(groups, columns);
        groups[0] = 999;
        columns[0] = 999;
        using var last = await selected.ReadNextRecordBatchAsync();
        Assert.Equal(new int?[] { 4 }, ((Int32Array)last.Column(0)).ToArray());
        using var first = await selected.ReadNextRecordBatchAsync();
        Assert.Equal(new int?[] { 1, 2, 3 }, ((Int32Array)first.Column(0)).ToArray());
        Assert.Null(await selected.ReadNextRecordBatchAsync());
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.GetRecordBatchReader(new[] { -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.GetRecordBatchReader(columns: new[] { 1 }));
        using var empty = reader.GetRecordBatchReader(System.Array.Empty<int>());
        Assert.Null(await empty.ReadNextRecordBatchAsync());
        using var noColumns = reader.GetRecordBatchReader(new[] { 0 }, System.Array.Empty<int>());
        using var noColumnBatch = await noColumns.ReadNextRecordBatchAsync();
        Assert.Equal(3, noColumnBatch.Length);
        Assert.Equal(0, noColumnBatch.ColumnCount);
    }

    [Fact]
    public async Task WritesChunkedColumnsAndTablesWithDifferentChunkBoundaries()
    {
        var schema = new ArrowSchema(new[] { new Field("id", Int32Type.Default, false), new Field("value", StringType.Default, true) }, null);
        using var ids1 = new Int32Array.Builder().Append(1).Build();
        using var ids2 = new Int32Array.Builder().Append(2).Append(3).Append(4).Build();
        using var labels1 = new StringArray.Builder().Append("a").Append("b").AppendNull().Build();
        using var labels2 = new StringArray.Builder().Append("d").Build();
        var table = new Table(schema, new[]
        {
            new Apache.Arrow.Column(schema.GetFieldByIndex(0), new IArrowArray[] { ids1, ids2 }),
            new Apache.Arrow.Column(schema.GetFieldByIndex(1), new IArrowArray[] { labels1, labels2 })
        });
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, leaveOpen: true))
        {
            writer.WriteTable(table, 2);
            writer.NewRowGroup(4);
            writer.WriteColumnChunk(new ChunkedArray(new IArrowArray[] { ids1, ids2 }));
            writer.WriteColumnChunk(new ChunkedArray(new IArrowArray[] { labels1, labels2 }));
            writer.Close();
        }
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        Assert.Equal(3, reader.NumRowGroups);
        using var batches = reader.GetRecordBatchReader(columns: new[] { 1, 0 });
        var ids = new List<int?>();
        var labels = new List<string?>();
        RecordBatch? batch;
        while ((batch = await batches.ReadNextRecordBatchAsync()) != null)
            using (batch)
            {
                ids.AddRange(((Int32Array)batch.Column(1)).ToArray());
                for (var i = 0; i < batch.Length; ++i) labels.Add(((StringArray)batch.Column(0)).GetString(i));
            }
        Assert.Equal(new int?[] { 1, 2, 3, 4, 1, 2, 3, 4 }, ids);
        Assert.Equal(new string?[] { "a", "b", null, "d", "a", "b", null, "d" }, labels);
    }

    [Fact]
    public async Task StoresInteroperableArrowSchemaAndMetadata()
    {
        var schema = new ArrowSchema(new[] { new Field("id", Int32Type.Default, false,
            new Dictionary<string, string> { ["field"] = "metadata" }) }, new Dictionary<string, string> { ["source"] = "Arrow" });
        using var batch = new RecordBatch(schema, new[] { new Int32Array.Builder().Append(7).Build() }, 1);
        using var output = new MemoryStream();
        using var options = new ArrowWriterPropertiesBuilder().StoreSchema().Build();
        using (var writer = new ArrowWriter(output, schema, arrowProperties: options, leaveOpen: true))
            writer.WriteRecordBatch(batch);
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        Assert.Equal("Arrow", reader.Schema.Metadata["source"]);
        Assert.Equal("metadata", reader.Schema.GetFieldByIndex(0).Metadata["field"]);
        Assert.True(reader.ParquetReader.FileMetaData.KeyValueMetadata.ContainsKey("ARROW:schema"));
        using var reference = new ParquetSharp.Arrow.FileReader(new MemoryStream(output.ToArray()));
        Assert.Equal("metadata", reference.Schema.GetFieldByIndex(0).Metadata["field"]);
        using var referenceStream = reference.GetRecordBatchReader();
        using var referenceBatch = await referenceStream.ReadNextRecordBatchAsync();
        Assert.Equal(7, ((Int32Array)referenceBatch.Column(0)).GetValue(0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TimestampCoercionRejectsLossUnlessExplicitlyAllowed(bool allowTruncation)
    {
        var type = new TimestampType(ArrowTimeUnit.Nanosecond, "UTC");
        var schema = new ArrowSchema(new[] { new Field("timestamp", type, true) }, null);
        var raw = new Int64Array.Builder().Append(-1234567).AppendNull().Append(1234567).Build();
        using var values = new TimestampArray(type, raw.ValueBuffer, raw.NullBitmapBuffer, raw.Length, raw.NullCount, 0);
        using var batch = new RecordBatch(schema, new[] { values }, 3);
        using var output = new MemoryStream();
        using var builder = new ArrowWriterPropertiesBuilder().CoerceTimestamps(ArrowTimeUnit.Microsecond).StoreSchema();
        if (allowTruncation) builder.AllowTruncatedTimestamps();
        using var properties = builder.Build();
        using (var writer = new ArrowWriter(output, schema, arrowProperties: properties, leaveOpen: true))
        {
            if (!allowTruncation)
            {
                Assert.Throws<ArgumentException>(() => writer.WriteRecordBatch(batch));
                return;
            }
            writer.WriteRecordBatch(batch);
            writer.Close();
        }
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        Assert.Equal(ArrowTimeUnit.Microsecond, ((TimestampType)reader.Schema.GetFieldByIndex(0).DataType).Unit);
        using var batches = reader.GetRecordBatchReader();
        using var read = await batches.ReadNextRecordBatchAsync();
        Assert.Equal(new long?[] { -1234, null, 1234 }, ((IEnumerable<long?>)read.Column(0)).ToArray());
        using var reference = new ParquetSharp.Arrow.FileReader(new MemoryStream(output.ToArray()));
        using var referenceBatches = reference.GetRecordBatchReader();
        using var referenceRead = await referenceBatches.ReadNextRecordBatchAsync();
        Assert.Equal(new long?[] { -1234, null, 1234 }, ((IEnumerable<long?>)referenceRead.Column(0)).ToArray());
    }

    [Fact]
    public void PropertiesAreSnapshotsAndConfigureAllSupportedOptions()
    {
        using var defaultProps = ArrowWriterProperties.GetDefault();
        Assert.False(defaultProps.CoerceTimestampsEnabled);
        Assert.Equal(ArrowTimeUnit.Second, defaultProps.CoerceTimestampsUnit);
        Assert.Equal(ArrowWriterProperties.WriterEngineVersion.V2, defaultProps.EngineVersion);
        Assert.True(defaultProps.CompliantNestedTypes);
        Assert.False(defaultProps.StoreSchema);
        Assert.False(defaultProps.TruncatedTimestampsAllowed);
        Assert.False(defaultProps.UseThreads);

        using var builder = new ArrowWriterPropertiesBuilder()
            .CoerceTimestamps(ArrowTimeUnit.Millisecond)
            .AllowTruncatedTimestamps()
            .StoreSchema()
            .UseThreads(true)
            .EngineVersion(ArrowWriterProperties.WriterEngineVersion.V1);
        using var first = builder.Build();
        using var second = builder
            .CoerceTimestamps(ArrowTimeUnit.Nanosecond)
            .DisallowTruncatedTimestamps()
            .DisableCompliantNestedTypes()
            .UseThreads(false)
            .EngineVersion(ArrowWriterProperties.WriterEngineVersion.V2)
            .Build();
        Assert.True(first.TruncatedTimestampsAllowed);
        Assert.False(second.TruncatedTimestampsAllowed);
        Assert.True(first.CompliantNestedTypes);
        Assert.False(second.CompliantNestedTypes);
        Assert.True(first.StoreSchema);
        Assert.True(first.CoerceTimestampsEnabled);
        Assert.Equal(ArrowTimeUnit.Millisecond, first.CoerceTimestampsUnit);
        Assert.Equal(ArrowTimeUnit.Nanosecond, second.CoerceTimestampsUnit);
        Assert.True(first.UseThreads);
        Assert.False(second.UseThreads);
        Assert.Equal(ArrowWriterProperties.WriterEngineVersion.V1, first.EngineVersion);
        Assert.Equal(ArrowWriterProperties.WriterEngineVersion.V2, second.EngineVersion);
        builder.Dispose();
        Assert.Throws<ObjectDisposedException>(() => builder.Build());

        using var read = ArrowReaderProperties.GetDefault();
        Assert.Equal(65536, read.BatchSize);
        Assert.False(read.GetReadDictionary(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => read.BatchSize = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => read.BatchSize = (long)int.MaxValue + 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => read.GetReadDictionary(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => read.SetReadDictionary(-1, true));
        read.SetReadDictionary(2, true);
        Assert.True(read.GetReadDictionary(2));
        Assert.False(read.GetReadDictionary(0));
        read.UseThreads = true;
        Assert.True(read.UseThreads);
        read.PreBuffer = true;
        Assert.True(read.PreBuffer);
        read.ArrowExtensionEnabled = true;
        Assert.True(read.ArrowExtensionEnabled);
        read.BinaryType = ArrowTypeId.LargeBinary;
        Assert.Equal(ArrowTypeId.LargeBinary, read.BinaryType);
        read.ListType = ArrowTypeId.LargeList;
        Assert.Equal(ArrowTypeId.LargeList, read.ListType);
        read.CoerceInt96TimestampUnit = ArrowTimeUnit.Millisecond;
        Assert.Equal(ArrowTimeUnit.Millisecond, read.CoerceInt96TimestampUnit);
        var cache = new CacheOptions(1024, 4096, false, 60);
        read.CacheOptions = cache;
        Assert.Equal(cache, read.CacheOptions);
        Assert.Throws<NotSupportedException>(() => read.BinaryType = ArrowTypeId.Int32);
        Assert.Throws<NotSupportedException>(() => read.ListType = ArrowTypeId.Struct);
        read.Dispose();
        Assert.Throws<ObjectDisposedException>(() => read.BatchSize);
    }

    [Theory]
    [InlineData(ArrowTimeUnit.Millisecond, null)]
    [InlineData(ArrowTimeUnit.Microsecond, "UTC")]
    [InlineData(ArrowTimeUnit.Microsecond, "America/New_York")]
    public async Task TimestampSchemasCompareStructurallyAndPreserveTimezone(ArrowTimeUnit unit, string? timezone)
    {
        var schema = new ArrowSchema(new[] { new Field("time", new TimestampType(unit, timezone), false) }, null);
        var equivalentSchema = new ArrowSchema(new[] { new Field("time", new TimestampType(unit, timezone), false) }, null);
        var value = new DateTimeOffset(1960, 2, 3, 4, 5, 6, TimeSpan.Zero).AddTicks(unit == ArrowTimeUnit.Microsecond ? 1230 : 0);
        using var batch = new RecordBatch(equivalentSchema,
            new[] { new TimestampArray.Builder(new TimestampType(unit, timezone)).Append(value).Build() }, 1);
        using var properties = new ArrowWriterPropertiesBuilder().StoreSchema().Build();
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, arrowProperties: properties, leaveOpen: true))
        {
            writer.WriteRecordBatch(batch);
            writer.Close();
        }
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        var type = (TimestampType)reader.Schema.GetFieldByIndex(0).DataType;
        Assert.Equal(unit, type.Unit);
        Assert.Equal(timezone ?? "", type.Timezone ?? "");
        using var batches = reader.GetRecordBatchReader();
        using var read = await batches.ReadNextRecordBatchAsync();
        Assert.Equal(((TimestampArray)batch.Column(0)).GetValue(0), ((TimestampArray)read.Column(0)).GetValue(0));
        using var reference = new ParquetSharp.Arrow.FileReader(new MemoryStream(output.ToArray()));
        Assert.Equal(timezone ?? "", ((TimestampType)reference.Schema.GetFieldByIndex(0).DataType).Timezone ?? "");
    }

    [Fact]
    public async Task RequiredReferenceColumnsCanBeReadWithoutChangingTheirSchema()
    {
        var schema = new ArrowSchema(new[] { new Field("label", StringType.Default, false) }, null);
        using var batch = new RecordBatch(schema, new[] { new StringArray.Builder().Append("required").Build() }, 1);
        using var output = new MemoryStream();
        using (var reference = new ParquetSharp.Arrow.FileWriter(output, schema, leaveOpen: true))
        {
            reference.WriteRecordBatch(batch);
            reference.Close();
        }
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        Assert.False(reader.Schema.GetFieldByIndex(0).IsNullable);
        using var batches = reader.GetRecordBatchReader();
        using var read = await batches.ReadNextRecordBatchAsync();
        Assert.False(read.Schema.GetFieldByIndex(0).IsNullable);
        Assert.Equal("required", ((StringArray)read.Column(0)).GetString(0));
    }

    [Fact]
    public async Task NestedFilesAndExtensionFieldsRoundTripAndExposeSchemaManifestHierarchy()
    {
        var listType = new ListType(Int32Type.Default);
        var extMetadata = new Dictionary<string, string>
        {
            ["ARROW:extension:name"] = "custom.ext",
            ["ARROW:extension:metadata"] = "{\"v\":1}"
        };
        var schema = new ArrowSchema(new[]
        {
            new Field("list", listType, true),
            new Field("extension", Int32Type.Default, true, extMetadata)
        }, null);
        using var values = new Int32Array.Builder().Append(1).Append(2).Append(3).Build();
        using var offsets = new Int32Array.Builder().Append(0).Append(2).Append(2).Append(3).Build();
        var validity = new ArrowBuffer.BitmapBuilder().Append(true).Append(false).Append(true).Build();
        using var list = new ListArray(listType, 3, offsets.ValueBuffer, values, validity, 1);
        using var extCol = new Int32Array.Builder().Append(10).AppendNull().Append(30).Build();
        using var batch = new RecordBatch(schema, new IArrowArray[] { list, extCol }, 3);
        using var writeProps = new ArrowWriterPropertiesBuilder().StoreSchema().Build();
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, arrowProperties: writeProps, leaveOpen: true))
        {
            writer.WriteRecordBatch(batch);
            writer.Close();
        }

        using var readProps = new ArrowReaderProperties { ArrowExtensionEnabled = true };
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()), arrowProperties: readProps);
        var manifest = reader.SchemaManifest;
        Assert.Equal(2, manifest.SchemaFields.Count);
        Assert.Equal(-1, manifest.SchemaFields[0].ColumnIndex);
        Assert.Single(manifest.SchemaFields[0].Children);
        Assert.Equal(0, manifest.SchemaFields[0].Children[0].ColumnIndex);
        Assert.Same(manifest.SchemaFields[0], manifest.GetParent(manifest.SchemaFields[0].Children[0]));
        Assert.Null(manifest.GetParent(manifest.SchemaFields[0]));
        Assert.Same(manifest.SchemaFields[0].Children[0], manifest.GetColumnField(0));
        Assert.Same(manifest.SchemaFields[1], manifest.GetColumnField(1));
        Assert.Equal("custom.ext", reader.Schema.GetFieldByIndex(1).Metadata["ARROW:extension:name"]);

        using var batches = reader.GetRecordBatchReader();
        using var read = await batches.ReadNextRecordBatchAsync();
        var readList = Assert.IsType<ListArray>(read.Column(0));
        Assert.False(readList.IsNull(0));
        Assert.True(readList.IsNull(1));
        Assert.False(readList.IsNull(2));
        Assert.Equal(new int?[] { 1, 2 }, ((Int32Array)readList.GetSlicedValues(0)).ToArray());
        Assert.Equal(new int?[] { 3 }, ((Int32Array)readList.GetSlicedValues(2)).ToArray());
        Assert.Equal(new int?[] { 10, null, 30 }, ((Int32Array)read.Column(1)).ToArray());
    }

    [Fact]
    public async Task ReadsAndWritesNanosecondTimestampsWithoutPrecisionLoss()
    {
        var type = new TimestampType(ArrowTimeUnit.Nanosecond, "UTC");
        var schema = new ArrowSchema(new[] { new Field("timestamp", type, true) }, null);
        using var values = new Int64Array.Builder().Append(1_000_000_123L).AppendNull().Append(-999_999_876L).Build();
        var array = new TimestampArray(type, values.ValueBuffer, values.NullBitmapBuffer, values.Length, values.NullCount, 0);
        using var batch = new RecordBatch(schema, new IArrowArray[] { array }, 3);
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, leaveOpen: true))
        {
            writer.WriteRecordBatch(batch);
            writer.Close();
        }
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        var readType = Assert.IsType<TimestampType>(reader.Schema.GetFieldByIndex(0).DataType);
        Assert.Equal(ArrowTimeUnit.Nanosecond, readType.Unit);
        using var batches = reader.GetRecordBatchReader();
        using var read = await batches.ReadNextRecordBatchAsync();
        var readTs = Assert.IsType<TimestampArray>(read.Column(0));
        Assert.Equal(new long?[] { 1_000_000_123L, null, -999_999_876L }, ((IEnumerable<long?>)readTs).ToArray());
    }

    [Fact]
    public async Task NestedTypesStructMapLargeListFixedSizeListAndDictionaryRoundTrip()
    {
        var structFieldA = new Field("a", Int32Type.Default, true);
        var structFieldB = new Field("b", StringType.Default, true);
        var structType = new StructType(new[] { structFieldA, structFieldB });
        var largeListType = new LargeListType(new Field("item", Int64Type.Default, true));
        var fixedListType = new FixedSizeListType(new Field("item", Int32Type.Default, true), 2);
        var mapEntriesField = new Field("entries", new StructType(new[]
        {
            new Field("key", StringType.Default, false),
            new Field("value", Int32Type.Default, true)
        }), false);
        var mapType = new MapType(mapEntriesField, false);
        var dictType = new DictionaryType(Int32Type.Default, StringType.Default, false);

        var schema = new ArrowSchema(new[]
        {
            new Field("s", structType, true),
            new Field("ll", largeListType, true),
            new Field("fsl", fixedListType, true),
            new Field("m", mapType, true),
            new Field("d", dictType, true)
        }, null);

        var sChildA = new Int32Array.Builder().Append(10).Append(0).AppendNull().Build();
        var sChildB = new StringArray.Builder().Append("x").Append("").Append("z").Build();
        var sValid = new ArrowBuffer.BitmapBuilder().Append(true).Append(false).Append(true).Build();
        var sArr = new StructArray(structType, 3, new IArrowArray[] { sChildA, sChildB }, sValid, 1);

        var llVals = new Int64Array.Builder().Append(100L).AppendNull().Append(200L).Build();
        var llOffsets = new Int64Array.Builder().Append(0L).Append(2L).Append(2L).Append(3L).Build();
        var llValid = new ArrowBuffer.BitmapBuilder().Append(true).Append(false).Append(true).Build();
        var llArr = new LargeListArray(largeListType, 3, llOffsets.ValueBuffer, llVals, llValid, 1);

        var fslVals = new Int32Array.Builder().Append(1).Append(2).Append(0).Append(0).Append(5).AppendNull().Build();
        var fslValid = new ArrowBuffer.BitmapBuilder().Append(true).Append(false).Append(true).Build();
        var fslArr = new FixedSizeListArray(fixedListType, 3, fslVals, fslValid, 1);

        var mapKeys = new StringArray.Builder().Append("k1").Append("k2").Append("k3").Build();
        var mapVals = new Int32Array.Builder().Append(11).AppendNull().Append(33).Build();
        var mapKv = new StructArray(mapEntriesField.DataType, 3, new IArrowArray[] { mapKeys, mapVals }, ArrowBuffer.Empty, 0);
        var mapOffsets = new Int32Array.Builder().Append(0).Append(2).Append(2).Append(3).Build();
        var mapValid = new ArrowBuffer.BitmapBuilder().Append(true).Append(false).Append(true).Build();
        var mapArr = new MapArray(mapType, 3, mapOffsets.ValueBuffer, mapKv, mapValid, 1);

        var dictValues = new StringArray.Builder().Append("alpha").Append("beta").Build();
        var dictIndices = new Int32Array.Builder().Append(0).AppendNull().Append(1).Build();
        var dictArr = new DictionaryArray(dictType, dictIndices, dictValues);

        using var batch = new RecordBatch(schema, new IArrowArray[] { sArr, llArr, fslArr, mapArr, dictArr }, 3);
        using var writeProps = new ArrowWriterPropertiesBuilder().StoreSchema().Build();
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, arrowProperties: writeProps, leaveOpen: true))
        {
            writer.WriteRecordBatch(batch);
            writer.Close();
        }

        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        using var batches = reader.GetRecordBatchReader();
        using var read = await batches.ReadNextRecordBatchAsync();
        Assert.Equal(3, read.Length);

        var rStruct = Assert.IsType<StructArray>(read.Column(0));
        Assert.False(rStruct.IsNull(0));
        Assert.True(rStruct.IsNull(1));
        Assert.False(rStruct.IsNull(2));
        Assert.Equal(10, ((Int32Array)rStruct.Fields[0]).GetValue(0));
        Assert.True(((Int32Array)rStruct.Fields[0]).IsNull(2));
        Assert.Equal("x", ((StringArray)rStruct.Fields[1]).GetString(0));
        Assert.Equal("z", ((StringArray)rStruct.Fields[1]).GetString(2));

        var rLargeList = Assert.IsType<LargeListArray>(read.Column(1));
        Assert.False(rLargeList.IsNull(0));
        Assert.True(rLargeList.IsNull(1));
        Assert.False(rLargeList.IsNull(2));
        Assert.Equal(new long?[] { 100L, null }, ((Int64Array)rLargeList.GetSlicedValues(0)).ToArray());
        Assert.Equal(new long?[] { 200L }, ((Int64Array)rLargeList.GetSlicedValues(2)).ToArray());

        var rFsl = Assert.IsType<FixedSizeListArray>(read.Column(2));
        Assert.False(rFsl.IsNull(0));
        Assert.True(rFsl.IsNull(1));
        Assert.False(rFsl.IsNull(2));
        Assert.Equal(new int?[] { 1, 2 }, ((Int32Array)rFsl.GetSlicedValues(0)).ToArray());
        Assert.Equal(new int?[] { 5, null }, ((Int32Array)rFsl.GetSlicedValues(2)).ToArray());

        var rMap = Assert.IsType<MapArray>(read.Column(3));
        Assert.False(rMap.IsNull(0));
        Assert.True(rMap.IsNull(1));
        Assert.False(rMap.IsNull(2));
        Assert.Equal(0, rMap.ValueOffsets[0]);
        Assert.Equal(2, rMap.ValueOffsets[1]);
        Assert.Equal(2, rMap.ValueOffsets[2]);
        Assert.Equal(3, rMap.ValueOffsets[3]);
        Assert.Equal(new[] { "k1", "k2", "k3" }, Enumerable.Range(0, 3).Select(i => ((StringArray)rMap.Keys).GetString(i)).ToArray());
        Assert.Equal(new int?[] { 11, null, 33 }, ((Int32Array)rMap.Values).ToArray());

        var rDict = Assert.IsType<DictionaryArray>(read.Column(4));
        var rIndices = Assert.IsType<Int32Array>(rDict.Indices);
        var rValues = Assert.IsType<StringArray>(rDict.Dictionary);
        Assert.False(rIndices.IsNull(0));
        Assert.True(rIndices.IsNull(1));
        Assert.False(rIndices.IsNull(2));
        Assert.Equal("alpha", rValues.GetString(rIndices.GetValue(0)!.Value));
        Assert.Equal("beta", rValues.GetString(rIndices.GetValue(2)!.Value));
    }

    [Fact]
    public async Task LargeAndViewBinaryTypesAndInt96CoercionWorkWithReaderProperties()
    {
        using var stream = new MemoryStream();
        using var pSchema = new Schema.GroupNode("schema", Repetition.Required, new Schema.Node[]
        {
            new Schema.PrimitiveNode("ts96", Repetition.Optional, LogicalType.None(), PhysicalType.Int96),
            new Schema.PrimitiveNode("str", Repetition.Optional, LogicalType.String(), PhysicalType.ByteArray),
            new Schema.PrimitiveNode("bin", Repetition.Optional, LogicalType.None(), PhysicalType.ByteArray)
        });
        using var pProps = new WriterPropertiesBuilder().Build();
        // Julian day 2440588 = 1970-01-01, plus 1 second (1_000_000_000 ns)
        var int96Val = new Int96(1_000_000_000, 0, 2440588);
        using (var pWriter = new ParquetFileWriter(stream, pSchema, pProps, leaveOpen: true))
        {
            using var rg = pWriter.AppendRowGroup();
            ((ColumnWriter<Int96>)rg.NextColumn()).WriteBatch(2, new short[] { 1, 0 }, null, new[] { int96Val });
            rg.NextColumn().LogicalWriter<string?>().WriteBatch(new[] { "hello", null });
            rg.NextColumn().LogicalWriter<byte[]?>().WriteBatch(new[] { new byte[] { 1, 2, 3 }, null });
            pWriter.Close();
        }

        using var readProps = new ArrowReaderProperties
        {
            CoerceInt96TimestampUnit = ArrowTimeUnit.Millisecond,
            BinaryType = ArrowTypeId.LargeBinary
        };
        readProps.SetReadDictionary(1, true);
        using var reader = new ArrowReader(new MemoryStream(stream.ToArray()), arrowProperties: readProps);
        Assert.Equal(ArrowTimeUnit.Millisecond, ((TimestampType)reader.Schema.GetFieldByIndex(0).DataType).Unit);
        Assert.Equal(ArrowTypeId.Dictionary, reader.Schema.GetFieldByIndex(1).DataType.TypeId);
        Assert.Equal(ArrowTypeId.LargeBinary, reader.Schema.GetFieldByIndex(2).DataType.TypeId);

        using var batches = reader.GetRecordBatchReader();
        using var read = await batches.ReadNextRecordBatchAsync();
        var ts = Assert.IsType<TimestampArray>(read.Column(0));
        Assert.Equal(new long?[] { 1000L, null }, ((IEnumerable<long?>)ts).ToArray());
        var dict = Assert.IsType<DictionaryArray>(read.Column(1));
        Assert.Equal("hello", ((LargeStringArray)dict.Dictionary).GetString(((Int32Array)dict.Indices).GetValue(0)!.Value));
        Assert.True(dict.Indices.IsNull(1));
        var largeBin = Assert.IsType<LargeBinaryArray>(read.Column(2));
        Assert.Equal(new byte[] { 1, 2, 3 }, largeBin.GetBytes(0).ToArray());
        Assert.True(largeBin.IsNull(1));
    }

    [Fact]
    public async Task SlicedNestedStructRoundTripsAcrossChunkedWrites()
    {
        var innerType = new StructType(new[]
        {
            new Field("label", StringType.Default, true)
        });
        var outerType = new StructType(new[]
        {
            new Field("id", Int32Type.Default, true),
            new Field("inner", innerType, true)
        });
        var schema = new ArrowSchema(new[] { new Field("outer", outerType, true) }, null);
        var ids = new Int32Array.Builder().Append(10).Append(20).Append(30).Append(40).Build();
        var labels = new StringArray.Builder().Append("a").Append("b").Append("c").Append("d").Build();
        var inner = new StructArray(innerType, 4, new IArrowArray[] { labels }, ArrowBuffer.Empty, 0);
        var outer = new StructArray(outerType, 4, new IArrowArray[] { ids, inner }, ArrowBuffer.Empty, 0);
        using var batch = new RecordBatch(schema, new IArrowArray[] { outer }, 4);
        using var sliced = batch.Slice(1, 2);
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, leaveOpen: true))
        {
            writer.WriteRecordBatch(sliced, chunkSize: 1);
            writer.Close();
        }

        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        using var batches = reader.GetRecordBatchReader();
        var readIds = new List<int?>();
        var readLabels = new List<string?>();
        RecordBatch? next;
        while ((next = await batches.ReadNextRecordBatchAsync()) != null)
        {
            using (next)
            {
                var readOuter = Assert.IsType<StructArray>(next.Column(0));
                readIds.AddRange(Assert.IsType<Int32Array>(readOuter.Fields[0]).ToArray());
                var readInner = Assert.IsType<StructArray>(readOuter.Fields[1]);
                var labelsRead = Assert.IsType<StringArray>(readInner.Fields[0]);
                for (var i = 0; i < next.Length; ++i) readLabels.Add(labelsRead.GetString(i));
            }
        }
        Assert.Equal(new int?[] { 20, 30 }, readIds);
        Assert.Equal(new string?[] { "b", "c" }, readLabels);
    }

    [Fact]
    public async Task NestedListOfStructsAndViewsInteroperateWithReferenceAndSupportChunkedRowGroups()
    {
        var innerStructType = new StructType(new[]
        {
            new Field("x", Int32Type.Default, true),
            new Field("y", StringType.Default, true)
        });
        var listOfStructType = new ListType(new Field("my_item", innerStructType, true));
        var schema = new ArrowSchema(new[]
        {
            new Field("items", listOfStructType, true),
            new Field("sv", StringViewType.Default, true),
            new Field("bv", BinaryViewType.Default, true),
            new Field("ts", new TimestampType(ArrowTimeUnit.Microsecond, "UTC"), true)
        }, null);

        var xVals = new Int32Array.Builder().Append(1).AppendNull().Append(3).Build();
        var yVals = new StringArray.Builder().Append("a").Append("b").AppendNull().Build();
        var structArr = new StructArray(innerStructType, 3, new IArrowArray[] { xVals, yVals }, ArrowBuffer.Empty, 0);
        var listOffsets = new Int32Array.Builder().Append(0).Append(2).Append(2).Append(3).Build();
        var listValid = new ArrowBuffer.BitmapBuilder().Append(true).Append(false).Append(true).Build();
        var listArr = new ListArray(listOfStructType, 3, listOffsets.ValueBuffer, structArr, listValid, 1);

        var svArr = new StringViewArray.Builder().Append("short").AppendNull().Append("a much longer string view value").Build();
        var bvArr = new BinaryViewArray.Builder().Append(new byte[] { 10, 20 }).AppendNull().Append(new byte[] { 30, 40, 50 }).Build();
        var tsArr = new TimestampArray.Builder(new TimestampType(ArrowTimeUnit.Microsecond, "UTC"))
            .Append(DateTimeOffset.UnixEpoch.AddMilliseconds(5))
            .AppendNull()
            .Append(DateTimeOffset.UnixEpoch.AddMilliseconds(10))
            .Build();

        using var batch = new RecordBatch(schema, new IArrowArray[] { listArr, svArr, bvArr, tsArr }, 3);
        using var writeProps = new ArrowWriterPropertiesBuilder()
            .CoerceTimestamps(ArrowTimeUnit.Nanosecond)
            .DisableCompliantNestedTypes()
            .Build();
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, arrowProperties: writeProps, leaveOpen: true))
        {
            // chunkSize = 1 forces slicing of nested List<Struct>, StringView, BinaryView, and Timestamp across 3 row groups
            writer.WriteRecordBatch(batch, chunkSize: 1);
            writer.Close();
        }

        using var pReader = new ParquetFileReader(new MemoryStream(output.ToArray()));
        Assert.Equal("list", pReader.FileMetaData.Schema.Column(0).Path.ToDotVector()[1]);
        Assert.Equal("my_item", pReader.FileMetaData.Schema.Column(0).Path.ToDotVector()[2]);

        using var readProps = new ArrowReaderProperties
        {
            ListType = ArrowTypeId.LargeList,
            BinaryType = ArrowTypeId.StringView
        };
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()), arrowProperties: readProps);
        Assert.Equal(ArrowTypeId.LargeList, reader.Schema.GetFieldByIndex(0).DataType.TypeId);
        Assert.Equal(ArrowTypeId.StringView, reader.Schema.GetFieldByIndex(1).DataType.TypeId);
        Assert.Equal(ArrowTimeUnit.Nanosecond, ((TimestampType)reader.Schema.GetFieldByIndex(3).DataType).Unit);

        using var batches = reader.GetRecordBatchReader();
        using var r0 = await batches.ReadNextRecordBatchAsync();
        using var r1 = await batches.ReadNextRecordBatchAsync();
        using var r2 = await batches.ReadNextRecordBatchAsync();
        Assert.Null(await batches.ReadNextRecordBatchAsync());

        var l0 = Assert.IsType<LargeListArray>(r0.Column(0));
        Assert.False(l0.IsNull(0));
        var s0 = Assert.IsType<StructArray>(l0.GetSlicedValues(0));
        Assert.Equal(2, s0.Length);
        Assert.Equal(new int?[] { 1, null }, ((Int32Array)s0.Fields[0]).ToArray());
        Assert.Equal("a", ((StringViewArray)s0.Fields[1]).GetString(0));
        Assert.Equal("b", ((StringViewArray)s0.Fields[1]).GetString(1));
        Assert.Equal("short", ((StringViewArray)r0.Column(1)).GetString(0));
        Assert.Equal(5_000_000L, ((TimestampArray)r0.Column(3)).GetValue(0));

        var l1 = Assert.IsType<LargeListArray>(r1.Column(0));
        Assert.True(l1.IsNull(0));
        Assert.True(r1.Column(1).IsNull(0));
        Assert.True(r1.Column(3).IsNull(0));

        var l2 = Assert.IsType<LargeListArray>(r2.Column(0));
        var s2 = Assert.IsType<StructArray>(l2.GetSlicedValues(0));
        Assert.Equal(1, s2.Length);
        Assert.Equal(3, ((Int32Array)s2.Fields[0]).GetValue(0));
        Assert.True(s2.Fields[1].IsNull(0));
        Assert.Equal("a much longer string view value", ((StringViewArray)r2.Column(1)).GetString(0));
        Assert.Equal(10_000_000L, ((TimestampArray)r2.Column(3)).GetValue(0));

        // Verify reference ParquetSharp.Arrow.FileReader can also read the nested List<Struct> file
        using var refReader = new ParquetSharp.Arrow.FileReader(new MemoryStream(output.ToArray()));
        using var refBatches = refReader.GetRecordBatchReader();
        using var ref0 = await refBatches.ReadNextRecordBatchAsync();
        var refList0 = Assert.IsType<ListArray>(ref0.Column(0));
        var refStruct0 = Assert.IsType<StructArray>(refList0.GetSlicedValues(0));
        Assert.Equal(new int?[] { 1, null }, ((Int32Array)refStruct0.Fields[0]).ToArray());
    }

    [Fact]
    public async Task EmptyBatchesAndMismatchedColumnsDoNotCorruptRowGroupState()
    {
        var schema = new ArrowSchema(new[] { new Field("a", Int32Type.Default, false), new Field("b", Int32Type.Default, false) }, null);
        using var one = new Int32Array.Builder().Append(1).Build();
        using var two = new Int32Array.Builder().Append(2).Append(3).Build();
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, leaveOpen: true))
        {
            writer.NewRowGroup();
            writer.WriteColumnChunk(one);
            Assert.Throws<ArgumentException>(() => writer.WriteColumnChunk(two));
            Assert.Throws<InvalidOperationException>(() => writer.Close());
            writer.WriteColumnChunk(one);
            writer.Close();
        }
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        Assert.Equal(1, reader.NumRowGroups);
        using var batches = reader.GetRecordBatchReader();
        using var read = await batches.ReadNextRecordBatchAsync();
        Assert.Equal(1, read.Length);
        using var emptyOutput = new MemoryStream();
        using (var writer = new ArrowWriter(emptyOutput, SimpleSchema(), leaveOpen: true))
        {
            using var emptyBatch = SimpleBatch();
            writer.WriteRecordBatch(emptyBatch);
            writer.Close();
        }
        using var emptyReader = new ArrowReader(new MemoryStream(emptyOutput.ToArray()));
        Assert.Equal(0, emptyReader.NumRowGroups);
    }

    [Fact]
    public void RejectsUnsupportedSchemaAndInvalidBatchesBeforeWriting()
    {
        using var output = new MemoryStream();
        Assert.Throws<NotSupportedException>(() => new ArrowWriter(output,
            new ArrowSchema(new[] { new Field("duration", DurationType.Millisecond, true) }, null), leaveOpen: true));
        Assert.Throws<NotSupportedException>(() => new ArrowWriter(output,
            new ArrowSchema(new[] { new Field("decimal", new Decimal128Type(38, 2), true) }, null), leaveOpen: true));
        using var writer = new ArrowWriter(output, SimpleSchema(), leaveOpen: true);
        using var invalid = new RecordBatch(SimpleSchema(), new[] { new Int32Array.Builder().AppendNull().Build() }, 1);
        Assert.Throws<ArgumentException>(() => writer.WriteRecordBatch(invalid));
        using var valid = SimpleBatch(1, 2);
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.WriteRecordBatch(valid, 0));
        Assert.Throws<InvalidOperationException>(() => writer.WriteBufferedRecordBatch(valid));
        Assert.Throws<InvalidOperationException>(() => writer.WriteColumnChunk(valid.Column(0)));
        writer.NewRowGroup(1);
        Assert.Throws<ArgumentException>(() => writer.WriteColumnChunk(valid.Column(0)));
        using var one = new Int32Array.Builder().Append(1).Build();
        writer.WriteColumnChunk(one);
        writer.Close();
        Assert.Throws<InvalidOperationException>(() => writer.WriteRecordBatch(valid));
    }

    [Fact]
    public void RejectsMalformedArrowBuffersBeforeNativeImport()
    {
        using var output = new MemoryStream();
        using var writer = new ArrowWriter(output, SimpleSchema(), leaveOpen: true);
        var shortValues = new ArrowBuffer(new byte[] { 1, 0, 0, 0 });
        using var malformed = new Int32Array(new ArrayData(Int32Type.Default, 2, 0, 0,
            new[] { ArrowBuffer.Empty, shortValues }));
        using var batch = new RecordBatch(SimpleSchema(), new[] { malformed }, 2);
        Assert.Throws<ArgumentException>(() => writer.WriteRecordBatch(batch));
        using var chunkWriter = new ArrowWriter(new MemoryStream(), SimpleSchema());
        chunkWriter.NewRowGroup(2);
        Assert.Throws<ArgumentException>(() => chunkWriter.WriteColumnChunk(malformed));

        var binarySchema = new ArrowSchema(new[] { new Field("value", BinaryType.Default, true) }, null);
        using var binaryWriter = new ArrowWriter(new MemoryStream(), binarySchema);
        var offsets = new ArrowBuffer.Builder<int>().Append(0).Append(4).Build();
        using var binary = new BinaryArray(new ArrayData(BinaryType.Default, 1, 0, 0,
            new[] { ArrowBuffer.Empty, offsets, new ArrowBuffer(new byte[] { 1 }) }));
        using var binaryBatch = new RecordBatch(binarySchema, new[] { binary }, 1);
        Assert.Throws<ArgumentException>(() => binaryWriter.WriteRecordBatch(binaryBatch));

        using var bitmap = new Int32Array(new ArrayData(Int32Type.Default, 9, 1, 0,
            new[] { new ArrowBuffer(new byte[] { 1 }), new ArrowBuffer(new byte[36]) }));
        using var bitmapBatch = new RecordBatch(SimpleSchema(), new[] { bitmap }, 9);
        using var bitmapWriter = new ArrowWriter(new MemoryStream(), SimpleSchema());
        Assert.Contains("bitmap", Assert.Throws<ArgumentException>(() => bitmapWriter.WriteRecordBatch(bitmapBatch)).Message);
    }

    [Fact]
    public async Task ReadsReferenceFilesAndHonorsCancellationAndLifetime()
    {
        using var output = new MemoryStream();
        using (var reference = new ParquetSharp.Arrow.FileWriter(output, SimpleSchema(), leaveOpen: true))
        {
            using var batch = SimpleBatch(3, 4, 5);
            reference.WriteRecordBatch(batch);
            reference.Close();
        }
        var reader = new ArrowReader(new MemoryStream(output.ToArray()), arrowProperties: new ArrowReaderProperties { BatchSize = 2 });
        using var stream = reader.GetRecordBatchReader();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await stream.ReadNextRecordBatchAsync(cancelled.Token));
        using var first = await stream.ReadNextRecordBatchAsync();
        Assert.Equal(new int?[] { 3, 4 }, ((Int32Array)first.Column(0)).ToArray());
        using var second = await stream.ReadNextRecordBatchAsync();
        Assert.Equal(new int?[] { 5 }, ((Int32Array)second.Column(0)).ToArray());
        reader.Dispose();
        Assert.Throws<ObjectDisposedException>(() => reader.NumRowGroups);
        Assert.Throws<ObjectDisposedException>(() => reader.GetRecordBatchReader());
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await stream.ReadNextRecordBatchAsync());
    }

    [Fact]
    public void SupportsPathsAndOutputWrappersAndEmptyFiles()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".parquet");
        try
        {
            using (var writer = new ArrowWriter(path, SimpleSchema()))
            {
                using var batch = SimpleBatch(9);
                writer.WriteRecordBatch(batch);
            }
            using var reader = new ArrowReader(path);
            Assert.Equal(1, reader.NumRowGroups);
        }
        finally { File.Delete(path); }
        using var output = new MemoryStream();
        using (var wrapper = new IO.OutputStream(output, leaveOpen: true))
        using (var writer = new ArrowWriter(wrapper, SimpleSchema())) writer.Close();
        using var input = new IO.RandomAccessFile(new MemoryStream(output.ToArray()));
        using var empty = new ArrowReader(input);
        Assert.Equal(0, empty.NumRowGroups);
    }

    [Fact]
    public void PropagatesOutputErrorsAndRejectsFurtherWrites()
    {
        using var output = new FailingOutputStream();
        using var writer = new ArrowWriter(output, SimpleSchema(), leaveOpen: true);
        using var batch = SimpleBatch(1, 2, 3);
        writer.WriteRecordBatch(batch);
        output.FailWrites = true;
        Assert.Throws<IOException>(() => writer.Close());
        Assert.Throws<InvalidOperationException>(() => writer.WriteRecordBatch(batch));
        writer.Dispose();
        Assert.True(output.CanWrite);
        Assert.Throws<ObjectDisposedException>(() => writer.NewRowGroup());
    }

    [Fact]
    public async Task ArrowCDataInterfaceZeroAllocWriteBatchAndSlicedBatchRoundTrip()
    {
        var schema = new ArrowSchema(new[]
        {
            new Field("id", Int64Type.Default, true),
            new Field("score", DoubleType.Default, false),
            new Field("name", StringType.Default, true)
        }, null);

        using var idCol = new Int64Array.Builder().Append(10L).AppendNull().Append(30L).Append(40L).Build();
        using var scoreCol = new DoubleArray.Builder().Append(1.5).Append(2.5).Append(3.5).Append(4.5).Build();
        using var nameCol = new StringArray.Builder().Append("a").Append("b").AppendNull().Append("d").Build();
        using var batch = new RecordBatch(schema, new IArrowArray[] { idCol, scoreCol, nameCol }, 4);

        using var warmupStream = new MemoryStream();
        using (var warmupWriter = new ArrowWriter(warmupStream, schema, leaveOpen: true))
        {
            warmupWriter.WriteRecordBatch(batch);
            warmupWriter.Close();
        }

        using var measuredStream = new MemoryStream(64 * 1024);
        using (var measuredWriter = new ArrowWriter(measuredStream, schema, leaveOpen: true))
        {
            var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            measuredWriter.WriteRecordBatch(batch);
            var afterBytes = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, afterBytes - beforeBytes);
            measuredWriter.Close();
        }

        // Verify slicing (non-zero offset and chunkSize splitting) does not dispose parent buffers and round-trips via CDI
        var slicedBatch = new RecordBatch(
            schema,
            new IArrowArray[]
            {
                ArrowArrayFactory.Slice(idCol, 1, 3),
                ArrowArrayFactory.Slice(scoreCol, 1, 3),
                ArrowArrayFactory.Slice(nameCol, 1, 3)
            },
            3);
        using var slicedStream = new MemoryStream();
        using (var slicedWriter = new ArrowWriter(slicedStream, schema, leaveOpen: true))
        {
            slicedWriter.WriteRecordBatch(slicedBatch, chunkSize: 2);
            slicedWriter.Close();
        }

        // Parent arrays must still be readable after sliced writes
        Assert.Equal(10L, idCol.GetValue(0));
        Assert.Equal("d", nameCol.GetString(3));

        using var reader = new ArrowReader(new MemoryStream(slicedStream.ToArray()));
        Assert.Equal(2, reader.NumRowGroups);
        using var batchReader = reader.GetRecordBatchReader();
        using var first = await batchReader.ReadNextRecordBatchAsync();
        using var second = await batchReader.ReadNextRecordBatchAsync();
        Assert.Null(await batchReader.ReadNextRecordBatchAsync());

        Assert.Equal(new long?[] { null, 30L }, ((Int64Array)first.Column(0)).ToArray());
        Assert.Equal(new double?[] { 2.5, 3.5 }, ((DoubleArray)first.Column(1)).ToArray());
        Assert.Equal(new[] { "b", null }, Enumerable.Range(0, 2).Select(i => first.Column(2).IsNull(i) ? null : ((StringArray)first.Column(2)).GetString(i)).ToArray());

        Assert.Equal(new long?[] { 40L }, ((Int64Array)second.Column(0)).ToArray());
        Assert.Equal(new double?[] { 4.5 }, ((DoubleArray)second.Column(1)).ToArray());
        Assert.Equal("d", ((StringArray)second.Column(2)).GetString(0));
    }

    private sealed class FailingOutputStream : MemoryStream
    {
        internal bool FailWrites { get; set; }
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (FailWrites) throw new IOException("Arrow output failure");
            base.Write(buffer, offset, count);
        }
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (FailWrites) throw new IOException("Arrow output failure");
            base.Write(buffer);
        }
    }

    private static ArrowSchema SimpleSchema() => new ArrowSchema(new[] { new Field("id", Int32Type.Default, false) }, null);
    private static RecordBatch SimpleBatch(params int[] values)
        => new RecordBatch(SimpleSchema(), new[] { new Int32Array.Builder().AppendRange(values).Build() }, values.Length);

    private static void AssertScalarEqual(IArrowArray expected, int expectedIndex, IArrowArray actual, int actualIndex)
    {
        Assert.Equal(expected.IsNull(expectedIndex), actual.IsNull(actualIndex));
        if (expected.IsNull(expectedIndex)) return;
        object? Value(IArrowArray array, int i) => array switch
        {
            BooleanArray a => a.GetValue(i), Int8Array a => a.GetValue(i), UInt8Array a => a.GetValue(i),
            Int16Array a => a.GetValue(i), UInt16Array a => a.GetValue(i), Int32Array a => a.GetValue(i),
            UInt32Array a => a.GetValue(i), Int64Array a => a.GetValue(i), UInt64Array a => a.GetValue(i),
            HalfFloatArray a => a.GetValue(i), FloatArray a => a.GetValue(i), DoubleArray a => a.GetValue(i), StringArray a => a.GetString(i),
            BinaryArray a => a.GetBytes(i).ToArray(), Date32Array a => a.GetValue(i),
            _ => throw new NotSupportedException()
        };
        Assert.Equal(Value(expected, expectedIndex), Value(actual, actualIndex));
    }
}
