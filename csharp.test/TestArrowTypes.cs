using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Apache.Arrow;
using Apache.Arrow.Arrays;
using Apache.Arrow.Ipc;
using Apache.Arrow.Types;
using Xunit;
using ArrowReader = ParquetSharpRust.Arrow.FileReader;
using ArrowWriter = ParquetSharpRust.Arrow.FileWriter;
using ArrowSchema = Apache.Arrow.Schema;
using ArrowTimeUnit = Apache.Arrow.Types.TimeUnit;

namespace ParquetSharpRust.Test;

public sealed class TestArrowTypes
{
    [Theory]
    [InlineData(9, 2, 32, false, true)]
    [InlineData(9, 2, 32, true, true)]
    [InlineData(18, 6, 64, false, true)]
    [InlineData(18, 6, 64, true, true)]
    [InlineData(9, 2, 128, false, false)]
    [InlineData(9, 2, 128, true, true)]
    [InlineData(18, 6, 128, true, false)]
    [InlineData(18, 6, 256, true, true)]
    [InlineData(28, 28, 128, false, true)]
    [InlineData(29, 0, 128, false, true)]
    [InlineData(29, 28, 256, false, true)]
    public async Task DecimalsInteroperateWithExactPrecisionScaleAndStorage(int precision, int scale, int width, bool integerStorage, bool storeSchema)
    {
        IArrowType type = width switch
        {
            32 => new Decimal32Type(precision, scale), 64 => new Decimal64Type(precision, scale),
            128 => new Decimal128Type(precision, scale), _ => new Decimal256Type(precision, scale)
        };
        var value = precision == 29 ? new decimal(-1, -1, -1, false, (byte)scale)
            : new decimal(12345, 0, 0, false, (byte)scale);
        using var array = DecimalArray(type, new decimal?[] { 0, -value, null, value, 0 });
        var schema = Schema(type);
        using var batch = new RecordBatch(schema, new[] { array }, 5);
        using var sliced = batch.Slice(1, 3);
        using var optionsBuilder = new Arrow.ArrowWriterPropertiesBuilder();
        if (storeSchema) optionsBuilder.StoreSchema();
        using var options = optionsBuilder.Build();
        using var propertiesBuilder = new WriterPropertiesBuilder();
        if (integerStorage) propertiesBuilder.EnableStoreDecimalAsInteger();
        using var properties = propertiesBuilder.Build();
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, properties, options, leaveOpen: true))
            writer.WriteRecordBatch(sliced, 2);
        using (var file = new ParquetFileReader(new MemoryStream(output.ToArray())))
        {
            var descriptor = file.FileMetaData.Schema.Column(0);
            Assert.Equal(precision, descriptor.TypePrecision);
            Assert.Equal(scale, descriptor.TypeScale);
            Assert.Equal(integerStorage && precision <= 18
                ? precision <= 9 ? PhysicalType.Int32 : PhysicalType.Int64 : PhysicalType.FixedLenByteArray, descriptor.PhysicalType);
        }
        await AssertDecimalRead(output.ToArray(), new decimal?[] { -value, null, value }, precision, scale, storeSchema ? width : 128);
        using (var reference = new ParquetSharp.Arrow.FileReader(new MemoryStream(output.ToArray())))
        using (var stream = reference.GetRecordBatchReader())
        {
            var actual = new List<decimal?>();
            RecordBatch? read;
            while ((read = await stream.ReadNextRecordBatchAsync()) != null)
                using (read)
                    actual.AddRange(DecimalValues(read.Column(0)));
            Assert.Equal(new decimal?[] { -value, null, value }, actual);
        }

        using var referenceOutput = new MemoryStream();
        using var referenceOptionsBuilder = new ParquetSharp.Arrow.ArrowWriterPropertiesBuilder();
        if (storeSchema) referenceOptionsBuilder.StoreSchema();
        using var referenceOptions = referenceOptionsBuilder.Build();
        using var referencePropertiesBuilder = new ParquetSharp.WriterPropertiesBuilder();
        if (integerStorage) referencePropertiesBuilder.EnableStoreDecimalAsInteger();
        using var referenceProperties = referencePropertiesBuilder.Build();
        using (var reference = new ParquetSharp.Arrow.FileWriter(referenceOutput, schema, referenceProperties, referenceOptions, leaveOpen: true))
        {
            reference.WriteRecordBatch(sliced, 2);
            reference.Close();
        }
        await AssertDecimalRead(referenceOutput.ToArray(), new decimal?[] { -value, null, value }, precision, scale, storeSchema ? width : 128);
    }

    [Theory]
    [InlineData("date64")]
    [InlineData("seconds")]
    [InlineData("millis")]
    [InlineData("micros")]
    [InlineData("durationSeconds")]
    [InlineData("durationMillis")]
    [InlineData("durationMicros")]
    [InlineData("durationNanos")]
    public async Task TemporalSlicesChunksAndStoredSchemaInteroperate(string kind)
    {
        using var array = TemporalArray(kind);
        var schema = Schema(array.Data.DataType);
        using var batch = new RecordBatch(schema, new[] { array }, array.Length);
        using var first = batch.Slice(1, 2);
        using var last = batch.Slice(3, 1);
        var expected = new[] { TemporalValue(array, 1), TemporalValue(array, 2), TemporalValue(array, 3) };
        var table = new Table(schema, new[]
        {
            new Apache.Arrow.Column(schema.GetFieldByIndex(0), new[] { first.Column(0), last.Column(0) })
        });
        using var options = new Arrow.ArrowWriterPropertiesBuilder().StoreSchema().Build();
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, arrowProperties: options, leaveOpen: true))
            writer.WriteTable(table, 1);
        await AssertTemporalRead(output.ToArray(), array.Data.DataType, expected);
        using (var reference = new ParquetSharp.Arrow.FileReader(new MemoryStream(output.ToArray())))
        using (var stream = reference.GetRecordBatchReader())
        {
            var rows = 0;
            RecordBatch? read;
            while ((read = await stream.ReadNextRecordBatchAsync()) != null)
                using (read)
                    for (var index = 0; index < read.Length; ++index, ++rows)
                        Assert.Equal(TemporalValue(array, rows + 1), TemporalValue(read.Column(0), index));
            Assert.Equal(3, rows);
        }
        using var referenceOutput = new MemoryStream();
        using var referenceOptions = new ParquetSharp.Arrow.ArrowWriterPropertiesBuilder().StoreSchema().Build();
        using (var reference = new ParquetSharp.Arrow.FileWriter(referenceOutput, schema, arrowProperties: referenceOptions, leaveOpen: true))
        {
            using var sliced = batch.Slice(1, 3);
            reference.WriteRecordBatch(sliced, 2);
            reference.Close();
        }
        await AssertTemporalRead(referenceOutput.ToArray(), schema.GetFieldByIndex(0).DataType, expected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RequiredReferencesAndDecimalSchemaWorkWithEncryption(bool encrypted)
    {
        var decimalType = new Decimal128Type(12, 2);
        var schema = new ArrowSchema(new[]
        {
            new Field("text", StringType.Default, false),
            new Field("bytes", BinaryType.Default, false),
            new Field("number", decimalType, false)
        }, null);
        using var batch = new RecordBatch(schema, new IArrowArray[]
        {
            new StringArray.Builder().Append("prefix").Append("").Append("hello").Build(),
            new BinaryArray.Builder().Append(new byte[] { 1 }.AsSpan()).Append(ReadOnlySpan<byte>.Empty).Append(new byte[] { 0, 255 }.AsSpan()).Build(),
            DecimalArray(decimalType, new decimal?[] { 0, -12.34m, 56.78m })
        }, 3);
        using var sliced = batch.Slice(1, 2);
        var key = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
        using var encryption = new FileEncryptionPropertiesBuilder(key).Build();
        using var propertiesBuilder = new WriterPropertiesBuilder();
        if (encrypted) propertiesBuilder.Encryption(encryption);
        using var properties = propertiesBuilder.Build();
        using var options = new Arrow.ArrowWriterPropertiesBuilder().StoreSchema().Build();
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, properties, options, leaveOpen: true))
        {
            using var invalid = new RecordBatch(schema, new IArrowArray[]
            {
                new StringArray.Builder().AppendNull().Build(),
                new BinaryArray.Builder().AppendNull().Build(),
                DecimalArray(decimalType, new decimal?[] { 1 })
            }, 1);
            Assert.Throws<ArgumentException>(() => writer.WriteRecordBatch(invalid));
            writer.WriteRecordBatch(sliced);
        }
        using var decryption = new FileDecryptionPropertiesBuilder().FooterKey(key).Build();
        using var readerProperties = ReaderProperties.GetDefaultReaderProperties();
        if (encrypted) readerProperties.FileDecryptionProperties = decryption;
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()), readerProperties);
        Assert.All(reader.Schema.FieldsList, field => Assert.False(field.IsNullable));
        using var stream = reader.GetRecordBatchReader();
        using var read = await stream.ReadNextRecordBatchAsync();
        Assert.Equal("", ((StringArray)read.Column(0)).GetString(0));
        Assert.Equal("hello", ((StringArray)read.Column(0)).GetString(1));
        Assert.Empty(((BinaryArray)read.Column(1)).GetBytes(0).ToArray());
        Assert.Equal(new byte[] { 0, 255 }, ((BinaryArray)read.Column(1)).GetBytes(1).ToArray());
        Assert.Equal(new decimal?[] { -12.34m, 56.78m }, DecimalValues(read.Column(2)));
        using var referenceDecryption = new ParquetSharp.FileDecryptionPropertiesBuilder().FooterKey(key).Build();
        using var referenceProperties = ParquetSharp.ReaderProperties.GetDefaultReaderProperties();
        if (encrypted) referenceProperties.FileDecryptionProperties = referenceDecryption;
        using var reference = new ParquetSharp.Arrow.FileReader(new MemoryStream(output.ToArray()), referenceProperties);
        using var referenceStream = reference.GetRecordBatchReader();
        using var referenceRead = await referenceStream.ReadNextRecordBatchAsync();
        Assert.Equal("hello", ((StringArray)referenceRead.Column(0)).GetString(1));
        Assert.Equal(new decimal?[] { -12.34m, 56.78m }, DecimalValues(referenceRead.Column(2)));
    }

    [Fact]
    public void RejectsDecimalOverflowAndParameterMismatchesBeforeMutatingWriter()
    {
        var type = new Decimal128Type(29, 2);
        var schema = Schema(type);
        using var raw = RawDecimal(type, BigInteger.One << 96);
        using var invalid = new RecordBatch(schema, new[] { raw }, 1);
        using var output = new MemoryStream();
        using var writer = new ArrowWriter(output, schema, leaveOpen: true);
        Assert.Throws<OverflowException>(() => writer.WriteRecordBatch(invalid));
        using var precision = RawDecimal(new Decimal128Type(2, 0), 100);
        var precisionSchema = Schema(precision.Data.DataType);
        using var precisionBatch = new RecordBatch(precisionSchema, new[] { precision }, 1);
        using var precisionOutput = new MemoryStream();
        using var precisionWriter = new ArrowWriter(precisionOutput, precisionSchema, leaveOpen: true);
        Assert.Throws<OverflowException>(() => precisionWriter.WriteRecordBatch(precisionBatch));
        foreach (var other in new[] { new Decimal128Type(28, 2), new Decimal128Type(29, 3) })
        {
            using var values = DecimalArray(other, new decimal?[] { 1 });
            using var batch = new RecordBatch(Schema(other), new[] { values }, 1);
            Assert.Throws<ArgumentException>(() => writer.WriteRecordBatch(batch));
            writer.NewRowGroup();
            Assert.Throws<ArgumentException>(() => writer.WriteColumnChunk(values));
            using var valid = DecimalArray(type, new decimal?[] { 1 });
            writer.WriteColumnChunk(valid);
        }
        writer.Close();
    }

    [Theory]
    [InlineData(30, 0)]
    [InlineData(29, 29)]
    [InlineData(10, -1)]
    public void RejectsDecimalSchemasOutsideExactManagedSubset(int precision, int scale)
    {
        using var output = new MemoryStream();
        Assert.Throws<NotSupportedException>(() => new ArrowWriter(output, Schema(new Decimal128Type(precision, scale))));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void RejectsTemporalLossRangeAndUnitMismatches()
    {
        using var millis = new Int64Array.Builder().Append(1).Build();
        using var date = new Date64Array(millis.ValueBuffer, millis.NullBitmapBuffer, 1, 0, 0);
        AssertInvalid(date, typeof(ArgumentException));
        using var pastDay = new Time32Array.Builder(ArrowTimeUnit.Millisecond).Append(86400000).Build();
        AssertInvalid(pastDay, typeof(ArgumentOutOfRangeException));
        using var negative = new Time64Array.Builder(ArrowTimeUnit.Microsecond).Append(-1).Build();
        AssertInvalid(negative, typeof(ArgumentOutOfRangeException));
        using var negativeNanos = new Time64Array.Builder(ArrowTimeUnit.Nanosecond).Append(-1).Build();
        AssertInvalid(negativeNanos, typeof(ArgumentOutOfRangeException));
        using var output = new MemoryStream();
        Assert.Throws<NotSupportedException>(() => new ArrowWriter(output, Schema(DurationType.Nanosecond)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ArrowWriter(output, Schema(new FixedSizeBinaryType(0))));
        var schema = Schema(new Time32Type(ArrowTimeUnit.Second));
        using var writer = new ArrowWriter(output, schema, leaveOpen: true);
        using var wrongUnit = new Time32Array.Builder(ArrowTimeUnit.Millisecond).Append(1).Build();
        using var batch = new RecordBatch(Schema(wrongUnit.Data.DataType), new[] { wrongUnit }, 1);
        Assert.Throws<ArgumentException>(() => writer.WriteRecordBatch(batch));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadsExternalFixedBinaryAndUuidWithoutChangingByteOrder(bool uuid)
    {
        var width = uuid ? 16 : 3;
        var bytes = Enumerable.Range(0, width * 4).Select(i => (byte)(i * 7)).ToArray();
        using var output = new MemoryStream();
        if (uuid)
        {
            using var writer = new ParquetSharp.ParquetFileWriter(output,
                new ParquetSharp.Column[] { new ParquetSharp.Column<Guid?>("value") });
            using var group = writer.AppendRowGroup();
            using var column = group.NextColumn().LogicalWriter<Guid?>();
            column.WriteBatch(new Guid?[]
            {
                new Guid(bytes.AsSpan(width, width), bigEndian: true), null,
                new Guid(bytes.AsSpan(3 * width, width), bigEndian: true)
            });
            column.Dispose();
            group.Dispose();
            writer.Close();
        }
        else
        {
            using var leaf = new ParquetSharp.Schema.PrimitiveNode("value", ParquetSharp.Repetition.Optional,
                ParquetSharp.LogicalType.None(), ParquetSharp.PhysicalType.FixedLenByteArray, width);
            using var root = new ParquetSharp.Schema.GroupNode("schema", ParquetSharp.Repetition.Required,
                new ParquetSharp.Schema.Node[] { leaf });
            using var writer = new ParquetSharp.ParquetFileWriter(output, root,
                new ParquetSharp.WriterPropertiesBuilder().Build(), leaveOpen: true);
            var pointer = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, pointer, bytes.Length);
                using (var group = writer.AppendRowGroup())
                using (var column = (ParquetSharp.ColumnWriter<ParquetSharp.FixedLenByteArray>)group.NextColumn())
                    column.WriteBatch(3, new short[] { 1, 0, 1 }, default, new[]
                    {
                        new ParquetSharp.FixedLenByteArray(pointer + width),
                        new ParquetSharp.FixedLenByteArray(pointer + 3 * width)
                    });
                writer.Close();
            }
            finally { Marshal.FreeHGlobal(pointer); }
        }
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()),
            arrowProperties: new Arrow.ArrowReaderProperties { BatchSize = 1 });
        Assert.Equal(width, ((FixedSizeBinaryType)reader.Schema.GetFieldByIndex(0).DataType).ByteWidth);
        using var stream = reader.GetRecordBatchReader();
        for (var row = 1; row < 4; ++row)
        {
            using var read = await stream.ReadNextRecordBatchAsync();
            var array = Assert.IsType<FixedSizeBinaryArray>(read.Column(0));
            Assert.Equal(row == 2, array.IsNull(0));
            if (row != 2) Assert.Equal(bytes.AsSpan(row * width, width).ToArray(), array.GetBytes(0).ToArray());
        }
        Assert.Null(await stream.ReadNextRecordBatchAsync());
    }

    [Theory]
    [InlineData("date64", ArrowTypeId.Date32)]
    [InlineData("seconds", ArrowTypeId.Time32)]
    [InlineData("millis", ArrowTypeId.Time32)]
    [InlineData("micros", ArrowTypeId.Time64)]
    public async Task WithoutStoredSchemaReadsCanonicalParquetTemporalTypes(string kind, ArrowTypeId expectedType)
    {
        using var array = TemporalArray(kind);
        var schema = Schema(array.Data.DataType);
        using var batch = new RecordBatch(schema, new[] { array }, array.Length);
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, leaveOpen: true))
            writer.WriteRecordBatch(batch);
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        Assert.Equal(expectedType, reader.Schema.GetFieldByIndex(0).DataType.TypeId);
        if (kind == "seconds")
            Assert.Equal(ArrowTimeUnit.Millisecond, ((Time32Type)reader.Schema.GetFieldByIndex(0).DataType).Unit);
        using var stream = reader.GetRecordBatchReader();
        using var read = await stream.ReadNextRecordBatchAsync();
        for (var i = 0; i < array.Length; ++i)
            Assert.Equal(TemporalValue(array, i), TemporalValue(read.Column(0), i));
    }

    [Fact]
    public async Task DecimalChunksAndBufferedBatchesPreserveValuesAndNulls()
    {
        var type = new Decimal256Type(18, 6);
        var schema = Schema(type);
        using var first = DecimalArray(type, new decimal?[] { -1.234567m, null });
        using var last = DecimalArray(type, new decimal?[] { 0, 9.876543m });
        using var output = new MemoryStream();
        using var options = new Arrow.ArrowWriterPropertiesBuilder().StoreSchema().Build();
        using (var writer = new ArrowWriter(output, schema, arrowProperties: options, leaveOpen: true))
        {
            writer.NewRowGroup();
            writer.WriteColumnChunk(new ChunkedArray(new[] { first, last }));
            writer.NewBufferedRowGroup();
            using (var batch = new RecordBatch(schema, new[] { first }, first.Length))
                writer.WriteBufferedRecordBatch(batch);
            using (var batch = new RecordBatch(schema, new[] { last }, last.Length))
                writer.WriteBufferedRecordBatch(batch);
        }
        await AssertDecimalRead(output.ToArray(), new decimal?[] { -1.234567m, null, 0, 9.876543m, -1.234567m, null, 0, 9.876543m },
            18, 6, 256);
    }

    [Fact]
    public void StoredDecimalSchemaMustMatchPrecisionAndScale()
    {
        var storedSchema = Schema(new Decimal128Type(12, 3));
        using var buffer = new MemoryStream();
        using (var ipc = new ArrowStreamWriter(buffer, storedSchema, leaveOpen: true)) ipc.WriteStart();
        var metadata = new Dictionary<string, string> { ["ARROW:schema"] = Convert.ToBase64String(buffer.ToArray()) };
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[]
        {
            new Column<decimal?>("value", LogicalType.Decimal(12, 2))
        }, keyValueMetadata: metadata, leaveOpen: true))
            writer.Close();
        Assert.Throws<ParquetException>(() => new ArrowReader(new MemoryStream(output.ToArray())));
    }

    [Fact]
    public async Task StoredSecondTimeRejectsSubsecondValuesInsteadOfTruncating()
    {
        using var buffer = new MemoryStream();
        using (var ipc = new ArrowStreamWriter(buffer, Schema(new Time32Type(ArrowTimeUnit.Second)), leaveOpen: true)) ipc.WriteStart();
        var metadata = new Dictionary<string, string> { ["ARROW:schema"] = Convert.ToBase64String(buffer.ToArray()) };
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[]
        {
            new Column<TimeSpan?>("value", LogicalType.Time(false, TimeUnit.Millis))
        }, keyValueMetadata: metadata, leaveOpen: true))
        {
            using (var group = writer.AppendRowGroup())
            using (var column = group.NextColumn().LogicalWriter<TimeSpan?>())
                column.WriteBatch(new TimeSpan?[] { TimeSpan.FromMilliseconds(1) });
            writer.Close();
        }
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        using var stream = reader.GetRecordBatchReader();
        await Assert.ThrowsAsync<ParquetException>(async () => await stream.ReadNextRecordBatchAsync());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReadsExternalByteAndFixedDecimalStorageAndRejectsUnscaledOverflow(bool variableBytes, bool overflow)
    {
        var unscaled = overflow ? BigInteger.One << 96 : new BigInteger(123456789);
        var bytes = new byte[16];
        var encoded = unscaled.ToByteArray(isUnsigned: false, isBigEndian: true);
        encoded.CopyTo(bytes, bytes.Length - encoded.Length);
        var pointer = Marshal.AllocHGlobal(bytes.Length);
        using var output = new MemoryStream();
        try
        {
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
            using var leaf = new ParquetSharp.Schema.PrimitiveNode("value", ParquetSharp.Repetition.Optional,
                ParquetSharp.LogicalType.Decimal(29, 4),
                variableBytes ? ParquetSharp.PhysicalType.ByteArray : ParquetSharp.PhysicalType.FixedLenByteArray,
                variableBytes ? -1 : bytes.Length);
            using var root = new ParquetSharp.Schema.GroupNode("schema", ParquetSharp.Repetition.Required,
                new ParquetSharp.Schema.Node[] { leaf });
            using var writer = new ParquetSharp.ParquetFileWriter(output, root,
                new ParquetSharp.WriterPropertiesBuilder().Build(), leaveOpen: true);
            using (var group = writer.AppendRowGroup())
            using (var column = group.NextColumn())
            {
                if (variableBytes)
                    ((ParquetSharp.ColumnWriter<ParquetSharp.ByteArray>)column).WriteBatch(2, new short[] { 1, 0 }, default,
                        new[] { new ParquetSharp.ByteArray(pointer, bytes.Length) });
                else
                    ((ParquetSharp.ColumnWriter<ParquetSharp.FixedLenByteArray>)column).WriteBatch(2, new short[] { 1, 0 }, default,
                        new[] { new ParquetSharp.FixedLenByteArray(pointer) });
            }
            writer.Close();
        }
        finally { Marshal.FreeHGlobal(pointer); }
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        using var stream = reader.GetRecordBatchReader();
        if (overflow)
            await Assert.ThrowsAsync<OverflowException>(async () => await stream.ReadNextRecordBatchAsync());
        else
        {
            using var read = await stream.ReadNextRecordBatchAsync();
            Assert.Equal(new decimal?[] { 12345.6789m, null }, DecimalValues(read.Column(0)));
        }
    }

    [Fact]
    public async Task ReadsAndWritesNanosecondTime64AndFixedSizeBinaryColumns()
    {
        var timeType = new Time64Type(ArrowTimeUnit.Nanosecond);
        var fsbType = new FixedSizeBinaryType(4);
        var schema = new ArrowSchema(new[]
        {
            new Field("time", timeType, true),
            new Field("fsb", fsbType, true)
        }, null);
        using var timeArr = new Time64Array.Builder(timeType).Append(123_456_789L).AppendNull().Append(0L).Build();
        var fsbData = new ArrowBuffer.Builder<byte>().Append(new byte[] { 1, 2, 3, 4, 0, 0, 0, 0, 9, 8, 7, 6 }).Build();
        var fsbValid = new ArrowBuffer.BitmapBuilder().Append(true).Append(false).Append(true).Build();
        using var fsbArr = new FixedSizeBinaryArray(new ArrayData(fsbType, 3, 1, 0, new[] { fsbValid, fsbData }));
        using var batch = new RecordBatch(schema, new IArrowArray[] { timeArr, fsbArr }, 3);
        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, leaveOpen: true))
        {
            writer.WriteRecordBatch(batch);
            writer.Close();
        }
        using var reader = new ArrowReader(new MemoryStream(output.ToArray()));
        Assert.Equal(ArrowTimeUnit.Nanosecond, ((Time64Type)reader.Schema.GetFieldByIndex(0).DataType).Unit);
        Assert.Equal(4, ((FixedSizeBinaryType)reader.Schema.GetFieldByIndex(1).DataType).ByteWidth);
        using var stream = reader.GetRecordBatchReader();
        using var read = await stream.ReadNextRecordBatchAsync();
        var readTime = Assert.IsType<Time64Array>(read.Column(0));
        Assert.Equal(new long?[] { 123_456_789L, null, 0L }, new long?[] { readTime.GetValue(0), readTime.GetValue(1), readTime.GetValue(2) });
        var readFsb = Assert.IsType<FixedSizeBinaryArray>(read.Column(1));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, readFsb.GetBytes(0).ToArray());
        Assert.True(readFsb.IsNull(1));
        Assert.Equal(new byte[] { 9, 8, 7, 6 }, readFsb.GetBytes(2).ToArray());
    }

    [Theory]
    [InlineData(9, 2, false)]
    [InlineData(9, 2, true)]
    [InlineData(18, 6, false)]
    [InlineData(18, 6, true)]
    [InlineData(28, 10, false)]
    [InlineData(29, 10, false)]
    [InlineData(29, 0, false)]
    public async Task ReadsDecimal128AndFixedSizeBinaryAlongsideMixedColumnsOverNativeCdi(
        int precision, int scale, bool storeDecimalAsInteger)
    {
        var decReqType = new Decimal128Type(precision, scale);
        var decOptType = new Decimal128Type(precision, scale);
        var fsbType = new FixedSizeBinaryType(8);
        var schema = new ArrowSchema(new[]
        {
            new Field("tid", StringType.Default, nullable: false),
            new Field("seq", Int64Type.Default, nullable: false),
            new Field("metric", DoubleType.Default, nullable: false),
            new Field("dec_req", decReqType, nullable: false),
            new Field("dec_opt", decOptType, nullable: true),
            new Field("fsb", fsbType, nullable: true)
        }, null);

        var maxVal = precision switch
        {
            9 => 9999999.99m,
            18 => 999999999999.999999m,
            28 => 123456789012345678.0123456789m,
            29 when scale == 10 => new decimal(-1, -1, -1, false, 10),
            _ => new decimal(-1, -1, -1, false, 0)
        };
        var expectedDecReq = new decimal[] { 0m, maxVal, -maxVal, 1m };
        var expectedDecOpt = new decimal?[] { -maxVal, null, maxVal, 0m };

        using var tidArr = new StringArray.Builder().Append("row-0").Append("row-1").Append("row-2").Append("row-3").Build();
        using var seqArr = new Int64Array.Builder().Append(10L).Append(20L).Append(30L).Append(40L).Build();
        using var metricArr = new DoubleArray.Builder().Append(1.5).Append(2.5).Append(3.5).Append(4.5).Build();

        var decReqBuilder = new Decimal128Array.Builder(decReqType);
        foreach (var v in expectedDecReq) decReqBuilder.Append(v);
        using var decReqArr = decReqBuilder.Build();

        using var decOptArr = DecimalArray(decOptType, expectedDecOpt);

        var fsbBytes = new ArrowBuffer.Builder<byte>()
            .Append(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 })
            .Append(new byte[8])
            .Append(new byte[] { 8, 7, 6, 5, 4, 3, 2, 1 })
            .Append(new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 })
            .Build();
        var fsbValidity = new ArrowBuffer.BitmapBuilder().Append(true).Append(false).Append(true).Append(true).Build();
        using var fsbArr = new FixedSizeBinaryArray(new ArrayData(fsbType, 4, 1, 0, new[] { fsbValidity, fsbBytes }));

        using var batch = new RecordBatch(schema, new IArrowArray[] { tidArr, seqArr, metricArr, decReqArr, decOptArr, fsbArr }, 4);
        using var propBuilder = new WriterPropertiesBuilder();
        propBuilder.Compression(Compression.Snappy);
        if (storeDecimalAsInteger) propBuilder.EnableStoreDecimalAsInteger();
        using var props = propBuilder.Build();

        using var output = new MemoryStream();
        using (var writer = new ArrowWriter(output, schema, props, leaveOpen: true))
        {
            writer.WriteRecordBatch(batch);
            writer.Close();
        }

        using var reader = new ArrowReader(new MemoryStream(output.ToArray()),
            arrowProperties: new Arrow.ArrowReaderProperties { BatchSize = 2 });
        using (var stream = reader.GetRecordBatchReader())
        {
            var actualTids = new List<string>();
            var actualSeqs = new List<long?>();
            var actualMetrics = new List<double?>();
            var actualDecReq = new List<decimal?>();
            var actualDecOpt = new List<decimal?>();
            var actualFsb = new List<byte[]?>();

            RecordBatch? read;
            while ((read = await stream.ReadNextRecordBatchAsync()) != null)
            {
                using (read)
                {
                    var tids = Assert.IsType<StringArray>(read.Column(0));
                    var seqs = Assert.IsType<Int64Array>(read.Column(1));
                    var metrics = Assert.IsType<DoubleArray>(read.Column(2));
                    var dReq = Assert.IsType<Decimal128Array>(read.Column(3));
                    var dOpt = Assert.IsType<Decimal128Array>(read.Column(4));
                    var fsb = Assert.IsType<FixedSizeBinaryArray>(read.Column(5));

                    Assert.Equal(precision, ((Decimal128Type)dReq.Data.DataType).Precision);
                    Assert.Equal(scale, ((Decimal128Type)dReq.Data.DataType).Scale);
                    Assert.Equal(0, dReq.NullCount);

                    for (var i = 0; i < read.Length; ++i)
                    {
                        actualTids.Add(tids.GetString(i));
                        actualSeqs.Add(seqs.GetValue(i));
                        actualMetrics.Add(metrics.GetValue(i));
                        actualDecReq.Add(dReq.GetValue(i));
                        actualDecOpt.Add(dOpt.GetValue(i));
                        actualFsb.Add(fsb.IsNull(i) ? null : fsb.GetBytes(i).ToArray());
                    }
                }
            }

            Assert.Equal(new[] { "row-0", "row-1", "row-2", "row-3" }, actualTids);
            Assert.Equal(new long?[] { 10L, 20L, 30L, 40L }, actualSeqs);
            Assert.Equal(new double?[] { 1.5, 2.5, 3.5, 4.5 }, actualMetrics);
            Assert.Equal(expectedDecReq.Select(v => (decimal?)v), actualDecReq);
            Assert.Equal(expectedDecOpt, actualDecOpt);
            Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, actualFsb[0]);
            Assert.Null(actualFsb[1]);
            Assert.Equal(new byte[] { 8, 7, 6, 5, 4, 3, 2, 1 }, actualFsb[2]);
            Assert.Equal(new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 }, actualFsb[3]);
        }

        using (var projectedStream = reader.GetRecordBatchReader(columns: new[] { 0, 3, 5 }))
        {
            Assert.Equal(new[] { "tid", "dec_req", "fsb" }, projectedStream.Schema.FieldsList.Select(f => f.Name));
            using var firstBatch = await projectedStream.ReadNextRecordBatchAsync();
            Assert.NotNull(firstBatch);
            Assert.Equal(2, firstBatch.Length);
            Assert.Equal(new decimal?[] { expectedDecReq[0], expectedDecReq[1] }, DecimalValues(firstBatch.Column(1)));
        }
    }

    private static void AssertInvalid(IArrowArray array, Type exceptionType)
    {
        var schema = Schema(array.Data.DataType);
        using var output = new MemoryStream();
        using var writer = new ArrowWriter(output, schema, leaveOpen: true);
        using var batch = new RecordBatch(schema, new[] { array }, array.Length);
        Assert.Throws(exceptionType, () => writer.WriteRecordBatch(batch));
        writer.Close();
    }

    private static ArrowSchema Schema(IArrowType type) => new ArrowSchema(new[] { new Field("value", type, true) }, null);

    private static IArrowArray DecimalArray(IArrowType type, IEnumerable<decimal?> values)
    {
        if (type is Decimal32Type decimal32)
        {
            var builder = new Decimal32Array.Builder(decimal32);
            foreach (var value in values) { if (value.HasValue) builder.Append(value.Value); else builder.AppendNull(); }
            return builder.Build();
        }
        if (type is Decimal64Type decimal64)
        {
            var builder = new Decimal64Array.Builder(decimal64);
            foreach (var value in values) { if (value.HasValue) builder.Append(value.Value); else builder.AppendNull(); }
            return builder.Build();
        }
        if (type is Decimal128Type decimal128)
        {
            var builder = new Decimal128Array.Builder(decimal128);
            foreach (var value in values) { if (value.HasValue) builder.Append(value.Value); else builder.AppendNull(); }
            return builder.Build();
        }
        var wideBuilder = new Decimal256Array.Builder((Decimal256Type)type);
        foreach (var value in values) { if (value.HasValue) wideBuilder.Append(value.Value); else wideBuilder.AppendNull(); }
        return wideBuilder.Build();
    }

    private static Decimal128Array RawDecimal(Decimal128Type type, BigInteger value)
    {
        var bytes = new byte[16];
        Assert.True(value.TryWriteBytes(bytes, out _, isUnsigned: false, isBigEndian: false));
        return new Decimal128Array(new ArrayData(type, 1, 0, 0,
            new[] { ArrowBuffer.Empty, new ArrowBuffer(bytes) }));
    }

    private static IEnumerable<decimal?> DecimalValues(IArrowArray array) => Enumerable.Range(0, array.Length)
        .Select(i => array switch
        {
            Decimal32Array number => number.GetValue(i), Decimal64Array number => number.GetValue(i),
            Decimal128Array number => number.GetValue(i), Decimal256Array number => number.GetValue(i),
            _ => throw new NotSupportedException()
        });

    private static async Task AssertDecimalRead(byte[] bytes, decimal?[] expected, int precision, int scale, int width)
    {
        using var reader = new ArrowReader(new MemoryStream(bytes), arrowProperties: new Arrow.ArrowReaderProperties { BatchSize = 1 });
        var type = reader.Schema.GetFieldByIndex(0).DataType;
        Assert.Equal(width switch
        {
            32 => ArrowTypeId.Decimal32, 64 => ArrowTypeId.Decimal64, 128 => ArrowTypeId.Decimal128, _ => ArrowTypeId.Decimal256
        }, type.TypeId);
        Assert.Equal(precision, type switch
        {
            Decimal32Type number => number.Precision, Decimal64Type number => number.Precision,
            Decimal128Type number => number.Precision, Decimal256Type number => number.Precision,
            _ => throw new NotSupportedException()
        });
        Assert.Equal(scale, type switch
        {
            Decimal32Type number => number.Scale, Decimal64Type number => number.Scale,
            Decimal128Type number => number.Scale, Decimal256Type number => number.Scale,
            _ => throw new NotSupportedException()
        });
        using var stream = reader.GetRecordBatchReader();
        var actual = new List<decimal?>();
        RecordBatch? read;
        while ((read = await stream.ReadNextRecordBatchAsync()) != null)
            using (read) actual.AddRange(DecimalValues(read.Column(0)));
        Assert.Equal(expected, actual);
    }

    private static IArrowArray TemporalArray(string kind) => kind switch
    {
        "date64" => new Date64Array.Builder().Append(new DateOnly(2000, 1, 1)).Append(new DateOnly(1960, 1, 1))
            .AppendNull().Append(new DateOnly(9999, 12, 31)).Build(),
        "seconds" => new Time32Array.Builder(ArrowTimeUnit.Second).Append(0).Append(1).AppendNull().Append(86399).Build(),
        "millis" => new Time32Array.Builder(ArrowTimeUnit.Millisecond).Append(0).Append(1).AppendNull().Append(86399999).Build(),
        "micros" => new Time64Array.Builder(ArrowTimeUnit.Microsecond).Append(0).Append(1).AppendNull().Append(86399999999).Build(),
        _ => new DurationArray.Builder(kind switch
        {
            "durationSeconds" => DurationType.Second, "durationMillis" => DurationType.Millisecond,
            "durationMicros" => DurationType.Microsecond, _ => DurationType.Nanosecond
        }).Append(0L).Append(long.MinValue).AppendNull().Append(long.MaxValue).Build()
    };

    private static object? TemporalValue(IArrowArray array, int index)
    {
        if (array.IsNull(index)) return null;
        return array switch
        {
            Date32Array date => date.GetDateOnly(index),
            Date64Array date => date.GetDateOnly(index),
            Time32Array time => time.GetTime(index),
            Time64Array time => time.GetTime(index),
            DurationArray duration => duration.GetValue(index),
            _ => throw new NotSupportedException()
        };
    }

    private static async Task AssertTemporalRead(byte[] bytes, IArrowType expectedType, object?[] expected)
    {
        using var reader = new ArrowReader(new MemoryStream(bytes), arrowProperties: new Arrow.ArrowReaderProperties { BatchSize = 1 });
        var type = reader.Schema.GetFieldByIndex(0).DataType;
        Assert.Equal(expectedType.TypeId, type.TypeId);
        if (expectedType is DurationType duration) Assert.Equal(duration.Unit, ((DurationType)type).Unit);
        if (expectedType is TimeType time) Assert.Equal(time.Unit, ((TimeType)type).Unit);
        using var stream = reader.GetRecordBatchReader();
        var values = new List<object?>();
        RecordBatch? read;
        while ((read = await stream.ReadNextRecordBatchAsync()) != null)
            using (read)
                for (var i = 0; i < read.Length; ++i) values.Add(TemporalValue(read.Column(0), i));
        Assert.Equal(expected, values);
    }
}
