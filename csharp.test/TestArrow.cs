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
            writer.Close();
            writer.Close();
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
    public void PropertiesAreSnapshotsAndRejectUnsupportedExecutionModes()
    {
        using var builder = new ArrowWriterPropertiesBuilder().CoerceTimestamps(ArrowTimeUnit.Millisecond).AllowTruncatedTimestamps().StoreSchema();
        using var first = builder.Build();
        using var second = builder.DisallowTruncatedTimestamps().DisableCompliantNestedTypes().Build();
        Assert.True(first.TruncatedTimestampsAllowed);
        Assert.False(second.TruncatedTimestampsAllowed);
        Assert.True(first.CompliantNestedTypes);
        Assert.False(second.CompliantNestedTypes);
        Assert.True(first.StoreSchema);
        Assert.True(first.CoerceTimestampsEnabled);
        Assert.Equal(ArrowTimeUnit.Millisecond, first.CoerceTimestampsUnit);
        Assert.False(first.UseThreads);
        Assert.Equal(ArrowWriterProperties.WriterEngineVersion.V2, first.EngineVersion);
        Assert.Throws<NotSupportedException>(() => builder.UseThreads(true));
        Assert.Throws<NotSupportedException>(() => builder.CoerceTimestamps(ArrowTimeUnit.Nanosecond));
        Assert.Throws<NotSupportedException>(() => builder.EngineVersion(ArrowWriterProperties.WriterEngineVersion.V1));
        builder.Dispose();
        Assert.Throws<ObjectDisposedException>(() => builder.Build());
        using var read = ArrowReaderProperties.GetDefault();
        Assert.Equal(65536, read.BatchSize);
        Assert.False(read.GetReadDictionary(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => read.BatchSize = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => read.BatchSize = (long)int.MaxValue + 1);
        Assert.Throws<NotSupportedException>(() => read.SetReadDictionary(0, true));
        Assert.Throws<NotSupportedException>(() => read.UseThreads = true);
        Assert.Throws<NotSupportedException>(() => read.PreBuffer = true);
        Assert.Throws<NotSupportedException>(() => read.ArrowExtensionEnabled = true);
        Assert.Throws<NotSupportedException>(() => read.BinaryType = ArrowTypeId.LargeBinary);
        Assert.Throws<NotSupportedException>(() => read.ListType = ArrowTypeId.LargeList);
        Assert.Throws<NotSupportedException>(() => read.CacheOptions = new CacheOptions(1, 2, false, 0));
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
    public void RejectsNestedFilesAndExtensionFieldsExplicitly()
    {
        var listType = new ListType(Int32Type.Default);
        var schema = new ArrowSchema(new[] { new Field("list", listType, true) }, null);
        using var values = new Int32Array.Builder().Append(1).Append(2).Build();
        using var offsets = new Int32Array.Builder().Append(0).Append(2).Build();
        using var list = new ListArray(listType, 1, offsets.ValueBuffer, values, ArrowBuffer.Empty);
        using var batch = new RecordBatch(schema, new[] { list }, 1);
        using var output = new MemoryStream();
        using (var reference = new ParquetSharp.Arrow.FileWriter(output, schema, leaveOpen: true))
        {
            reference.WriteRecordBatch(batch);
            reference.Close();
        }
        Assert.Throws<NotSupportedException>(() => new ArrowReader(new MemoryStream(output.ToArray())));
        var extensionSchema = new ArrowSchema(new[]
        {
            new Field("extension", Int32Type.Default, true, new Dictionary<string, string> { ["ARROW:extension:name"] = "unsupported" })
        }, null);
        using var empty = new MemoryStream();
        Assert.Throws<NotSupportedException>(() => new ArrowWriter(empty, extensionSchema));
        Assert.Equal(0, empty.Length);
    }

    [Fact]
    public void RejectsExternalNanosecondTimestampsInsteadOfInterpretingThemAsMicroseconds()
    {
        var type = new TimestampType(ArrowTimeUnit.Nanosecond, "UTC");
        var schema = new ArrowSchema(new[] { new Field("timestamp", type, false) }, null);
        using var batch = new RecordBatch(schema,
            new[] { new TimestampArray.Builder(type).Append(DateTimeOffset.UnixEpoch.AddTicks(10)).Build() }, 1);
        using var output = new MemoryStream();
        using (var reference = new ParquetSharp.Arrow.FileWriter(output, schema, leaveOpen: true))
        {
            reference.WriteRecordBatch(batch);
            reference.Close();
        }
        Assert.Throws<NotSupportedException>(() => new ArrowReader(new MemoryStream(output.ToArray())));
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
            new ArrowSchema(new[] { new Field("list", new ListType(Int32Type.Default), true) }, null), leaveOpen: true));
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
