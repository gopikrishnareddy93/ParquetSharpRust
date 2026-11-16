using System;
using System.IO;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestWriterProperties
{
    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(18)]
    [InlineData(19)]
    [InlineData(29)]
    public void DecimalStoragePolicyReachesSchemaAndRoundTrips(int precision)
    {
        var scale = precision == 1 ? 0 : 2;
        var maximum = precision == 29 ? 123456789012345678901234567m
            : decimal.Parse(new string('9', precision), System.Globalization.CultureInfo.InvariantCulture)
                / (scale == 0 ? 1 : 100);
        var required = new[] { maximum, -maximum, 0m, scale == 0 ? 1m : -1.239m };
        var expected = (decimal[])required.Clone();
        if (scale != 0) expected[3] = -1.23m;
        var optional = new decimal?[] { maximum, null, -maximum, 0m };
        using var builder = new WriterPropertiesBuilder();
        Assert.False(builder.Build().StoreDecimalAsInteger);
        foreach (var integerStorage in new[] { true, false })
        {
            if (integerStorage) builder.EnableStoreDecimalAsInteger();
            else builder.DisableStoreDecimalAsInteger();
            using var properties = builder.Build();
            Assert.Equal(integerStorage, properties.StoreDecimalAsInteger);
            // An existing properties snapshot must not follow later builder changes.
            if (integerStorage) builder.DisableStoreDecimalAsInteger();
            else builder.EnableStoreDecimalAsInteger();
            var physical = integerStorage && precision <= 18
                ? precision <= 9 ? PhysicalType.Int32 : PhysicalType.Int64
                : PhysicalType.FixedLenByteArray;
            using var output = new MemoryStream();
            using (var writer = new ParquetFileWriter(output, new Column[] {
                new Column<decimal>("required", LogicalType.Decimal(precision, scale)),
                new Column<decimal?>("optional", LogicalType.Decimal(precision, scale))
            }, null, properties, leaveOpen: true))
            {
                Assert.Equal(physical, writer.Schema.Column(0).PhysicalType);
                var physicalSystemType = physical == PhysicalType.Int32 ? typeof(int)
                    : physical == PhysicalType.Int64 ? typeof(long) : typeof(byte[]);
                Assert.Equal((physicalSystemType, typeof(decimal), typeof(decimal)),
                    writer.Schema.Column(0).GetSystemTypes(LogicalTypeFactory.Default, null));
                Assert.Equal((physicalSystemType, typeof(decimal), typeof(decimal?)),
                    writer.Schema.Column(1).Apply(LogicalTypeFactory.Default, new DecimalDescriptorVisitor()));
                if (physical != PhysicalType.FixedLenByteArray) Assert.Equal(-1, writer.Schema.Column(0).TypeLength);
                using var group = writer.AppendRowGroup();
                var column = group.NextColumn();
                Assert.Equal(physical, column.Type);
                column.LogicalWriter<decimal>(2).WriteBatch(required);
                group.NextColumn().LogicalWriter<decimal?>(2).WriteBatch(optional);
                writer.Close();
            }
            using (var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(output.ToArray())))
            using (var reader = new ParquetSharp.ParquetFileReader(input))
            {
                Assert.Equal((ParquetSharp.PhysicalType)physical, reader.FileMetaData.Schema.Column(0).PhysicalType);
                using var group = reader.RowGroup(0);
                using var values = group.Column(0).LogicalReader<decimal>();
                using var nullableValues = group.Column(1).LogicalReader<decimal?>();
                Assert.Equal(expected, values.ReadAll(required.Length));
                Assert.Equal(optional, nullableValues.ReadAll(optional.Length));
            }
            using var ourInput = new MemoryStream(output.ToArray());
            using var ourReader = new ParquetFileReader(ourInput);
            using var ourGroup = ourReader.RowGroup(0);
            using var ourValues = ourGroup.Column(0).LogicalReader<decimal>();
            using var ourNullable = ourGroup.Column(1).LogicalReader<decimal?>();
            Assert.Equal(expected, ourValues.ReadAll(required.Length));
            Assert.Equal(optional, ourNullable.ReadAll(optional.Length));
        }
    }

    private sealed class DecimalDescriptorVisitor : IColumnDescriptorVisitor<(Type, Type, Type)>
    {
        public (Type, Type, Type) OnColumnDescriptor<TPhysical, TLogical, TElement>() =>
            (typeof(TPhysical), typeof(TLogical), typeof(TElement));
    }

    [Theory]
    [InlineData(true, 9)]
    [InlineData(true, 18)]
    [InlineData(false, 9)]
    public void DecimalIntegerStorageStillRejectsPrecisionOverflow(bool nullable, int precision)
    {
        using var properties = new WriterPropertiesBuilder().EnableStoreDecimalAsInteger().Build();
        using var output = new MemoryStream();
        using var writer = new ParquetFileWriter(output, new Column[] {
            nullable ? new Column<decimal?>("value", LogicalType.Decimal(precision, 0))
                : new Column<decimal>("value", LogicalType.Decimal(precision, 0))
        }, null, properties);
        using var group = writer.AppendRowGroup();
        var column = group.NextColumn();
        var value = precision == 9 ? 1000000000m : 1000000000000000000m;
        if (nullable)
            Assert.Throws<OverflowException>(() => column.LogicalWriter<decimal?>().WriteBatch(new decimal?[] { value }));
        else
            Assert.Throws<OverflowException>(() => column.LogicalWriter<decimal>().WriteBatch(new[] { value }));
    }

    [Theory]
    [InlineData(9, false)]
    [InlineData(9, true)]
    [InlineData(18, false)]
    [InlineData(18, true)]
    public void EncryptedDecimalStoragePreservesSelectedPhysicalLayout(int precision, bool integerStorage)
    {
        var key = new byte[16];
        Array.Fill(key, (byte)13);
        using var encryption = new FileEncryptionPropertiesBuilder(key).Build();
        using var builder = new WriterPropertiesBuilder().Encryption(encryption);
        if (integerStorage) builder.EnableStoreDecimalAsInteger();
        using var properties = builder.Build();
        using var output = new MemoryStream();
        var expected = new decimal?[] { -123.45m, null, 0m, 987.65m };
        using (var writer = new ParquetFileWriter(output, new Column[] {
            new Column<decimal?>("amount", LogicalType.Decimal(precision, 2))
        }, null, properties, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<decimal?>().WriteBatch(expected);
            writer.Close();
        }
        using var decryption = new FileDecryptionPropertiesBuilder().FooterKey(key).Build();
        using var readerProperties = new ReaderProperties { FileDecryptionProperties = decryption };
        using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()), readerProperties);
        var physical = integerStorage ? precision <= 9 ? PhysicalType.Int32 : PhysicalType.Int64 : PhysicalType.FixedLenByteArray;
        Assert.Equal(physical, reader.FileMetaData.Schema.Column(0).PhysicalType);
        using var rowGroup = reader.RowGroup(0);
        using var values = rowGroup.Column(0).LogicalReader<decimal?>();
        Assert.Equal(expected, values.ReadAll(expected.Length));
        using var referenceDecryption = new ParquetSharp.FileDecryptionPropertiesBuilder().FooterKey(key).Build();
        using var referenceProperties = ParquetSharp.ReaderProperties.GetDefaultReaderProperties();
        referenceProperties.FileDecryptionProperties = referenceDecryption;
        using var referenceInput = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(output.ToArray()));
        using var referenceReader = new ParquetSharp.ParquetFileReader(referenceInput, referenceProperties);
        Assert.Equal((ParquetSharp.PhysicalType)physical, referenceReader.FileMetaData.Schema.Column(0).PhysicalType);
        using var referenceGroup = referenceReader.RowGroup(0);
        using var referenceValues = referenceGroup.Column(0).LogicalReader<decimal?>();
        Assert.Equal(expected, referenceValues.ReadAll(expected.Length));
        Assert.Throws<NotSupportedException>(() => new WriterPropertiesBuilder().Encryption(encryption)
            .EnableWritePageIndex("amount").Build());
        Assert.Throws<NotSupportedException>(() => new WriterPropertiesBuilder().Encryption(encryption)
            .EnableWritePageIndex().DisableWritePageIndex("amount").Build());
    }

    [Fact]
    public void PerColumnPageIndexesAreSnapshotsAndValidateEffectiveStatistics()
    {
        using var path = new Schema.ColumnPath(new[] { "literal.dot" });
        using var builder = new WriterPropertiesBuilder().DisableStatistics()
            .EnableStatistics(path).EnableWritePageIndex(path);
        using var properties = builder.Build();
        builder.DisableWritePageIndex(path);
        Assert.False(properties.WritePageIndex);
        Assert.True(properties.WritePageIndexForPath(path));
        Assert.False(properties.PageChecksumEnabled);
        using var other = new Schema.ColumnPath("other");
        Assert.False(properties.WritePageIndexForPath(other));
        Assert.Throws<ArgumentNullException>(() => properties.WritePageIndexForPath(null!));
        Assert.Throws<ArgumentException>(() => builder.EnableWritePageIndex("bad\0path"));
        Assert.Throws<InvalidOperationException>(() =>
            new WriterPropertiesBuilder().DisableStatistics("id").EnableWritePageIndex("id").Build());
        using var selective = new WriterPropertiesBuilder().EnableWritePageIndex()
            .DisableWritePageIndex("other").DisableStatistics("other").Build();
        Assert.False(selective.WritePageIndexForPath(other));
        using var output = new MemoryStream();
        using var writer = new ParquetFileWriter(output, new Column[] {
            new Column<int>("literal.dot"), new Column<int>("other")
        }, null, properties, leaveOpen: true);
        using var group = writer.AppendRowGroup();
        group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 2 });
        group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 3, 4 });
        writer.Close();
        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(output.ToArray()));
        using var reader = new ParquetSharp.ParquetFileReader(input);
        using var readGroup = reader.RowGroup(0);
        using var first = readGroup.MetaData.GetColumnChunkMetaData(0);
        using var second = readGroup.MetaData.GetColumnChunkMetaData(1);
        Assert.True(first.IsStatsSet);
        Assert.False(second.IsStatsSet);
        using var values = readGroup.Column(0).LogicalReader<int>();
        Assert.Equal(new[] { 1, 2 }, values.ReadAll(2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void DictionaryDefaultsAndOverridesApplyToMixedSchemas(int mode)
    {
        using var builder = new WriterPropertiesBuilder();
        if (mode == 1) builder.EnableDictionary();
        if (mode == 2) builder.DisableDictionary();
        if (mode == 3) builder.EnableDictionary().DisableDictionary();
        if (mode == 4) builder.DisableDictionary().EnableDictionary();
        using var properties = builder.Build();
        // Mutating a builder must not change its already-built dictionary policy.
        builder.EnableDictionary();
        var columns = new Column[] {
            new Column<int?>("id"), new Column<decimal?>("amount", LogicalType.Decimal(29, 3)),
            new Column<DateTime>("timestamp"), new Column<Guid>("uuid"),
            new Column<string>("text.with.dot"), new Column<byte[]>("binary")
        };
        var ids = new int?[] { 1, null, 1, 2 };
        var amounts = new decimal?[] { 1.234m, null, 1.234m, -2m };
        var timestamps = new[] { DateTime.UnixEpoch, DateTime.UnixEpoch, DateTime.UnixEpoch, DateTime.UnixEpoch };
        var uuids = new[] { Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty };
        var text = new string?[] { "same", null, "", "same" };
        var binary = new byte[]?[] { new byte[] { 1 }, null, Array.Empty<byte>(), new byte[] { 1 } };
        var path = Path.GetTempFileName();
        try
        {
            using (var file = mode == 5 ? new ParquetFileWriter(path, columns)
                : new ParquetFileWriter(path, columns, properties))
            {
                for (var index = 0; index < 2; ++index)
                {
                    using var group = file.AppendRowGroup();
                    group.NextColumn().LogicalWriter<int?>(2).WriteBatch(ids);
                    group.NextColumn().LogicalWriter<decimal?>(2).WriteBatch(amounts);
                    group.NextColumn().LogicalWriter<DateTime>(2).WriteBatch(timestamps);
                    group.NextColumn().LogicalWriter<Guid>(2).WriteBatch(uuids);
                    group.NextColumn().LogicalWriter<string?>(2).WriteBatch(text);
                    group.NextColumn().LogicalWriter<byte[]?>(2).WriteBatch(binary);
                }
                file.Close();
            }
            using var reader = new ParquetSharp.ParquetFileReader(path);
            for (var index = 0; index < 2; ++index)
            {
                using var group = reader.RowGroup(index);
                for (var column = 0; column < columns.Length; ++column)
                {
                    using var metadata = group.MetaData.GetColumnChunkMetaData(column);
                    var expected = mode == 1 || mode == 4 || ((mode == 0 || mode == 5) && column >= 4);
                    Assert.Equal(expected, Array.Exists(metadata.Encodings,
                        encoding => encoding == ParquetSharp.Encoding.RleDictionary));
                }
                using var idReader = group.Column(0).LogicalReader<int?>();
                using var amountReader = group.Column(1).LogicalReader<decimal?>();
                using var timestampReader = group.Column(2).LogicalReader<DateTime>();
                using var uuidReader = group.Column(3).LogicalReader<Guid>();
                using var textReader = group.Column(4).LogicalReader<string?>();
                using var binaryReader = group.Column(5).LogicalReader<byte[]?>();
                Assert.Equal(ids, idReader.ReadAll(4));
                Assert.Equal(amounts, amountReader.ReadAll(4));
                Assert.Equal(timestamps, timestampReader.ReadAll(4));
                Assert.Equal(uuids, uuidReader.ReadAll(4));
                Assert.Equal(text, textReader.ReadAll(4));
                var actualBinary = binaryReader.ReadAll(4);
                for (var value = 0; value < binary.Length; ++value) Assert.Equal(binary[value], actualBinary[value]);
            }
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MultiplePagesAndGroupsPreserveOffsetsAndValues(bool dictionary)
    {
        using var builder = new WriterPropertiesBuilder()
            .Compression(Compression.Snappy).DataPagesize(128).DictionaryPagesizeLimit(128).WriteBatchSize(16);
        if (dictionary) builder.EnableDictionary();
        else builder.DisableDictionary();
        using var properties = builder.Build();
        var path = Path.GetTempFileName();
        try
        {
            var integers = new int[4096];
            var text = new string?[4096];
            for (var index = 0; index < integers.Length; ++index)
            {
                integers[index] = index - 2048;
                text[index] = index % 7 == 0 ? null : new string('x', index % 128) + index;
            }
            using (var file = new ParquetFileWriter(path,
                new Column[] { new Column<int>("id"), new Column<string>("text") }, properties))
            {
                for (var groupIndex = 0; groupIndex < 2; ++groupIndex)
                {
                    using var group = file.AppendRowGroup();
                    using var ids = group.NextColumn().LogicalWriter<int>(37);
                    ids.WriteBatch(integers);
                    using var strings = group.NextColumn().LogicalWriter<string?>(37);
                    strings.WriteBatch(text);
                }
                file.Close();
            }
            using var reader = new ParquetSharp.ParquetFileReader(path);
            Assert.Equal(2, reader.FileMetaData.NumRowGroups);
            for (var groupIndex = 0; groupIndex < 2; ++groupIndex)
            {
                using var group = reader.RowGroup(groupIndex);
                using var ids = group.Column(0).LogicalReader<int>();
                using var strings = group.Column(1).LogicalReader<string?>();
                Assert.Equal(integers, ids.ReadAll(integers.Length));
                Assert.Equal(text, strings.ReadAll(text.Length));
            }
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(Compression.Uncompressed, false)]
    [InlineData(Compression.Snappy, true)]
    [InlineData(Compression.Gzip, false)]
    [InlineData(Compression.Brotli, true)]
    [InlineData(Compression.Zstd, true)]
    [InlineData(Compression.Lz4, false)]
    [InlineData(Compression.Lz4Frame, true)]
    public void OptionsReachFileMetadata(Compression compression, bool enabled)
    {
        using var builder = new WriterPropertiesBuilder()
            .Compression(compression).CreatedBy("property-test")
            .DataPagesize(pageSize: 128).DictionaryPagesizeLimit(128)
            .MaxRowGroupLength(100).WriteBatchSize(2);
        if (enabled) builder.EnableDictionary().EnableStatistics();
        else builder.DisableDictionary().DisableStatistics();
        if (compression == Compression.Gzip) builder.CompressionLevel(9);
        if (compression == Compression.Brotli) builder.CompressionLevel(11);
        if (compression == Compression.Zstd) builder.CompressionLevel(3);
        using var properties = builder.Build();
        builder.Compression(Compression.Snappy).CreatedBy("changed");
        Assert.Equal("property-test", properties.CreatedBy);
        Assert.Equal(128, properties.DataPageSize);
        var path = Path.GetTempFileName();
        try
        {
            using (var file = new ParquetFileWriter(path, new Column[] { new Column<int>("value", fieldId: 42) },
                logicalTypeFactory: LogicalTypeFactory.Default, writerProperties: properties))
            {
                using var group = file.AppendRowGroup();
                group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 1, 1, 2 });
                file.Close();
            }
            var expectedCompression = compression == Compression.Lz4Frame ? Compression.Lz4 : compression;
            using var reader = new ParquetSharp.ParquetFileReader(path);
            Assert.Equal("property-test", reader.FileMetaData.CreatedBy);
            var descriptor = reader.FileMetaData.Schema.Column(0);
            Assert.Equal(42, descriptor.SchemaNode.FieldId);
            Assert.IsType<ParquetSharp.IntLogicalType>(descriptor.LogicalType);
            using var groupReader = reader.RowGroup(0);
            using var metadata = groupReader.MetaData.GetColumnChunkMetaData(0);
            Assert.Equal((ParquetSharp.Compression)expectedCompression, metadata.Compression);
            Assert.Equal(enabled, metadata.IsStatsSet);
            Assert.Equal(enabled, Array.Exists(metadata.Encodings, encoding => encoding == ParquetSharp.Encoding.RleDictionary));
            using var ourReader = new ParquetFileReader(path);
            using var ourGroupReader = ourReader.RowGroup(0);
            using var ourMetadata = ourGroupReader.MetaData.GetColumnChunkMetaData(0);
            Assert.Equal(expectedCompression, ourMetadata.Compression);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DefaultsAndInvalidOptionsAreExplicit()
    {
        using var ours = new WriterPropertiesBuilder().Build();
        using var referenceBuilder = new ParquetSharp.WriterPropertiesBuilder();
        using var reference = referenceBuilder.Build();
        Assert.Equal(reference.DataPageSize, ours.DataPageSize);
        Assert.Equal(reference.DictionaryPagesizeLimit, ours.DictionaryPagesizeLimit);
        Assert.Equal(reference.MaxRowGroupLength, ours.MaxRowGroupLength);
        Assert.Equal(reference.WriteBatchSize, ours.WriteBatchSize);
        Assert.Equal(ParquetVersion.PARQUET_2_LATEST, ours.Version);
        Assert.Equal(Encoding.RleDictionary, ours.DictionaryIndexEncoding);
        Assert.Equal(Encoding.Plain, ours.DictionaryPageEncoding);
        using var versionOne = new WriterPropertiesBuilder().Version(ParquetVersion.PARQUET_1_0).Build();
        Assert.Equal(ParquetVersion.PARQUET_1_0, versionOne.Version);
        Assert.Throws<ArgumentOutOfRangeException>(() => new WriterPropertiesBuilder().DataPagesize(0));
        Assert.Throws<ArgumentException>(() => new WriterPropertiesBuilder().CompressionLevel(3).Build());
        Assert.Throws<ArgumentException>(() => new WriterPropertiesBuilder().Compression(Compression.Lz4).CompressionLevel(1).Build());
        Assert.Throws<ArgumentException>(() => new WriterPropertiesBuilder().Compression(Compression.Lz4Frame).CompressionLevel(1).Build());
        Assert.Throws<ArgumentOutOfRangeException>(() => new WriterPropertiesBuilder().Compression(Compression.Gzip).CompressionLevel(10).Build());
        Assert.Throws<ArgumentOutOfRangeException>(() => new WriterPropertiesBuilder().Compression(Compression.Brotli).CompressionLevel(-1).Build());
        Assert.Throws<ArgumentOutOfRangeException>(() => new WriterPropertiesBuilder().Compression(Compression.Brotli).CompressionLevel(12).Build());
        Assert.Throws<NotSupportedException>(() => new WriterPropertiesBuilder().Compression(Compression.Lzo));
        Assert.Throws<NotSupportedException>(() => new WriterPropertiesBuilder().Compression(Compression.Bz2));
        Assert.Throws<NotSupportedException>(() => new WriterPropertiesBuilder().Compression(Compression.Lz4Hadoop));
        using var nanos = LogicalType.Timestamp(true, TimeUnit.Nanos);
        Assert.Equal(TimeUnit.Nanos, Assert.IsType<TimestampLogicalType>(nanos).TimeUnit);
        Assert.Throws<NotSupportedException>(() => new Column<DateTime>("value", nanos));
        Assert.Throws<NotSupportedException>(() => new Column<int>("value", LogicalType.Int(16, true)));
    }

    [Fact]
    public void MaximumRowsApplyAcrossBatches()
    {
        using var properties = new WriterPropertiesBuilder().MaxRowGroupLength(3).Build();
        using var stream = new MemoryStream();
        using var file = new ParquetFileWriter(stream, new Column[] { new Column<int>("value") }, null, properties);
        using var group = file.AppendRowGroup();
        using var writer = group.NextColumn().LogicalWriter<int>(bufferLength: 1);
        writer.WriteBatch(new[] { 1, 2, 3 });
        Assert.Throws<ParquetException>(() => writer.WriteBatch(new[] { 4 }));
        Assert.Throws<InvalidOperationException>(() => file.Close());
    }
}
