using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using TextEncoding = System.Text.Encoding;
using Xunit;

namespace ParquetSharpRust.Test;

[Collection("Managed memory pool")]
public sealed class TestParquetFileReader
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StringBatchesReuseRepeatedValuesWithoutChangingTheDecodedRows(bool nullable)
    {
        var longValue = new string('x', 256);
        var repeated = Enumerable.Range(0, 707).Select(i => (i % 7) switch
        {
            0 or 2 => "tag-\u00e9-end",
            1 or 3 => "tag-\u00e8-end",
            4 => string.Empty,
            5 => nullable ? null : "required",
            _ => longValue
        });
        var unique = Enumerable.Range(0, 512).Select(i => $"unique-{i:D4}").ToArray();
        var input = repeated.Concat(unique).ToArray();

        using var output = new MemoryStream();
        using var field = new Schema.PrimitiveNode(
            "category", nullable ? Repetition.Optional : Repetition.Required, LogicalType.String(), PhysicalType.ByteArray);
        using var schema = new Schema.GroupNode("schema", Repetition.Required, new[] { field });
        using var properties = new WriterPropertiesBuilder().Build();
        using (var writer = new ParquetFileWriter(output, schema, properties, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            using var column = group.NextColumn().LogicalWriter<string?>();
            column.WriteBatch(input);
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()));
        using var rowGroup = reader.RowGroup(0);
        using var labels = rowGroup.Column(0).LogicalReader<string?>();
        Assert.Equal(7, labels.Skip(7));
        var batch = new string?[700];
        Assert.Equal(batch.Length, labels.ReadBatch(batch));
        Assert.Equal(input.Skip(7).Take(batch.Length), batch);
        Assert.Same(batch[0], batch[2]);
        Assert.Same(batch[1], batch[3]);
        Assert.Equal(unique, labels.ReadAll(unique.Length));
        Assert.False(labels.HasNext);
    }

    [Fact]
    public void EmptyStringBatchesDoNotAllocateACache()
    {
        const int batchSize = 256;
        const int controlSize = batchSize - 1;
        const int measuredBatches = 4;
        var input = new string[(1 + measuredBatches) * (batchSize + controlSize)];
        Array.Fill(input, string.Empty);
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[] { new Column<string>("label") }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            using var column = group.NextColumn().LogicalWriter<string>();
            column.WriteBatch(input);
            writer.Close();
        }

        output.Position = 0;
        using var reader = new ParquetFileReader(output, leaveOpen: true);
        using var rowGroup = reader.RowGroup(0);
        using var labels = rowGroup.Column(0).LogicalReader<string>();
        var batch = new string[batchSize];
        var control = batch.AsSpan(0, controlSize);
        MeasureReadBatch(labels, control);
        MeasureReadBatch(labels, batch);

        // The smaller batch takes the same reader path without enabling the string cache.
        var controlAllocated = long.MaxValue;
        var cacheEligibleAllocated = long.MaxValue;
        for (var i = 0; i < measuredBatches; ++i)
        {
            controlAllocated = Math.Min(controlAllocated, MeasureReadBatch(labels, control));
            cacheEligibleAllocated = Math.Min(cacheEligibleAllocated, MeasureReadBatch(labels, batch));
        }

        Assert.InRange(cacheEligibleAllocated, 0, controlAllocated);

        static long MeasureReadBatch(LogicalColumnReader<string> reader, Span<string> destination)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var rows = reader.ReadBatch(destination);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(destination.Length, rows);
            return allocated;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsNullableBinaryAcrossNativeDecodeBatches(bool useDictionary)
    {
        var input = new byte[]?[3_100];
        input[1_024] = new byte[] { 0, 255 };
        input[1_025] = Array.Empty<byte>();
        input[2_047] = input[1_024];
        input[2_048] = new byte[] { 1, 2, 3 };
        input[^1] = Array.Empty<byte>();

        using var output = new MemoryStream();
        var propertiesBuilder = new WriterPropertiesBuilder();
        if (useDictionary) propertiesBuilder.EnableDictionary();
        else propertiesBuilder.DisableDictionary();
        using var properties = propertiesBuilder.Build();
        using (var writer = new ParquetFileWriter(output, new Column[] { new Column<byte[]>("data") },
                   null, properties, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            using var column = group.NextColumn().LogicalWriter<byte[]?>();
            column.WriteBatch(input);
            writer.Close();
        }

        output.Position = 0;
        using var reader = new ParquetFileReader(output, leaveOpen: true);
        using var groupReader = reader.RowGroup(0);
        using var data = groupReader.Column(0).LogicalReader<byte[]?>();
        Assert.Equal(input, data.ReadAll(input.Length));
    }

    [Fact]
    public void LargeDictionaryExpansionDoesNotStageTheEntirePayload()
    {
        const int valueSize = 1024;
        const int valueCount = 16 * 1024 + 1;
        var value = new byte[valueSize];
        value[^1] = 42;
        var input = new byte[]?[valueCount + 2];
        Array.Fill(input, value);
        input[2047] = null;
        input[2048] = Array.Empty<byte>();
        using var output = new MemoryStream();
        using var properties = new WriterPropertiesBuilder().EnableDictionary().Build();
        using (var writer = new ParquetFileWriter(output, new Column[] { new Column<byte[]>("data") },
                   null, properties, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            using var column = group.NextColumn().LogicalWriter<byte[]?>();
            column.WriteBatch(input);
            writer.Close();
        }

        output.Position = 0;
        using var reader = new ParquetFileReader(output, leaveOpen: true);
        using var rowGroup = reader.RowGroup(0);
        using var metadata = rowGroup.MetaData.GetColumnChunkMetaData(0);
        Assert.NotNull(metadata.DictionaryPageOffset);
        var live = MemoryPool.NativeBytesAllocated;
        MemoryPool.ResetNativePeakMemory();
        using var columnReader = rowGroup.Column(0);
        var peak = MemoryPool.NativeMaxMemory - live;
        Assert.True(peak < 24L * 1024 * 1024, $"Native peak was {peak:N0} bytes");

        using var binary = columnReader.LogicalReader<byte[]?>();
        Assert.Equal(input, binary.ReadAll(input.Length));
    }

    [Fact]
    public void ReadsFileAndRowGroupMetadataFromPathAndStream()
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output,
                   new Column[] { new Column<int>("id"), new Column<string>("label") },
                   leaveOpen: true,
                   keyValueMetadata: new System.Collections.Generic.Dictionary<string, string> { ["origin"] = "test" }))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 5, 8, 13 });
            group.NextColumn().LogicalWriter<string?>().WriteBatch(new string?[] { "a", "b", "c" });
            writer.Close();
        }

        var bytes = output.ToArray();
        using var reader = new ParquetFileReader(new MemoryStream(bytes), leaveOpen: true);
        using var referenceRandomAccess = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(bytes));
        using var referenceReader = new ParquetSharp.ParquetFileReader(referenceRandomAccess);
        var metadata = reader.FileMetaData;
        var referenceMetadata = referenceReader.FileMetaData;
        Assert.Equal(2, metadata.NumColumns);
        Assert.Equal(1, metadata.NumRowGroups);
        Assert.Equal(3, metadata.NumRows);
        Assert.Equal("test", metadata.KeyValueMetadata["origin"]);
        Assert.Equal(2, metadata.Schema.NumColumns);
        Assert.Equal(referenceMetadata.NumSchemaElements, metadata.NumSchemaElements);
        Assert.Equal("id", metadata.Schema.Column(0).Name);
        Assert.Equal(PhysicalType.Int32, metadata.Schema.Column(0).PhysicalType);
        Assert.IsType<IntLogicalType>(metadata.Schema.Column(0).LogicalType);
        Assert.Equal((int)referenceMetadata.Version, (int)metadata.Version);
        Assert.Equal(referenceMetadata.MetadataSize, metadata.Size);
        Assert.Equal(referenceMetadata.WriterVersion.Application, metadata.WriterVersion.Application);
        Assert.Equal(referenceMetadata.WriterVersion.Major, metadata.WriterVersion.Major);
        Assert.Equal(referenceMetadata.WriterVersion.Minor, metadata.WriterVersion.Minor);
        Assert.Equal(referenceMetadata.WriterVersion.Patch, metadata.WriterVersion.Patch);

        using var rowGroup = reader.RowGroup(0);
        var rowGroupMetadata = rowGroup.MetaData;
        Assert.Equal(2, rowGroupMetadata.NumColumns);
        Assert.Equal(3, rowGroupMetadata.NumRows);
        Assert.True(rowGroupMetadata.TotalByteSize > 0);
        Assert.True(rowGroupMetadata.TotalCompressedSize > 0);
        Assert.NotNull(rowGroupMetadata.FileOffset);
        Assert.True(rowGroupMetadata.FileOffset >= 4);
        Assert.Equal((short)0, rowGroupMetadata.Ordinal);
        var column = rowGroupMetadata.GetColumnChunkMetaData(0);
        Assert.Equal(Compression.Snappy, column.Compression);
        Assert.Equal(PhysicalType.Int32, column.Type);
        Assert.Equal(3, column.NumValues);
        Assert.True(column.TotalCompressedSize > 0);
        Assert.Equal(rowGroupMetadata.FileOffset, column.DataPageOffset);
        Assert.Null(column.DictionaryPageOffset);
        Assert.Null(column.IndexPageOffset);
        Assert.NotEmpty(column.EncodingStats);
        Assert.Contains(column.EncodingStats, stat => stat.PageType == PageType.DataPageV2 && stat.Encoding == Encoding.Plain && stat.Count == 1);
        Assert.Empty(column.KeyValueMetadata);
        var column1 = rowGroupMetadata.GetColumnChunkMetaData(1);
        Assert.NotNull(column1.DictionaryPageOffset);
        Assert.True(column1.DataPageOffset > column1.DictionaryPageOffset);
        Assert.Contains(column1.EncodingStats, stat => stat.PageType == PageType.DictionaryPage && stat.Encoding == Encoding.Plain && stat.Count == 1);
        Assert.Contains(column1.EncodingStats, stat => stat.PageType == PageType.DataPageV2 && stat.Encoding == Encoding.RleDictionary && stat.Count == 1);
        Assert.Equal(column.TotalCompressedSize + column1.TotalCompressedSize, rowGroupMetadata.TotalCompressedSize);
        Assert.True(column.IsStatsSet);
        Assert.Equal(5, column.Statistics!.MinUntyped);
        Assert.Equal(13, column.Statistics.MaxUntyped);
        Assert.Throws<ArgumentOutOfRangeException>(() => rowGroupMetadata.GetColumnChunkMetaData(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.RowGroup(1));
    }

    [Fact]
    public void RejectsMalformedInputAndHonorsStreamOwnership()
    {
        using var empty = new MemoryStream();
        Assert.Throws<ArgumentException>(() => new ParquetFileReader(empty, leaveOpen: true));
        Assert.True(empty.CanRead);
        Assert.Throws<ArgumentException>(() => new ParquetFileReader(new DisposedStream()));

        Assert.Throws<ParquetException>(() =>
            new ParquetFileReader(new MemoryStream(new byte[] { 1, 2, 3 })));
    }

    [Fact]
    public void ReaderMetadataRemainsAvailableAfterClose()
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[] { new Column<int>("id") }, leaveOpen: true))
        {
            writer.Close();
        }
        var reader = new ParquetFileReader(new MemoryStream(output.ToArray()));
        var metadata = reader.FileMetaData;
        reader.Close();
        Assert.Equal(0, metadata.NumRows);
        Assert.Throws<ObjectDisposedException>(() => reader.FileMetaData);
        metadata.Dispose();
        Assert.Equal("schema", metadata.Schema.Name);
    }

    [Fact]
    public void ReadsPhysicalAndLogicalColumnBatches()
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(
                   output,
                   new Column[] { new Column<int>("id"), new Column<string>("label"), new Column<int?>("optional") },
                   leaveOpen: true))
        {
            using (var group = writer.AppendRowGroup())
            {
                group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 4, 7, 9 });
                group.NextColumn().LogicalWriter<string?>().WriteBatch(new string?[] { "alpha", null, "gamma" });
                group.NextColumn().LogicalWriter<int?>().WriteBatch(new int?[] { 10, null, 30 });
            }
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()));
        using var rowGroup = reader.RowGroup(0);
        using var physical = rowGroup.Column(0);
        Assert.Equal(PhysicalType.Int32, physical.Type);
        Assert.Equal(0, physical.ColumnIndex);
        Assert.Equal(typeof(int), physical.Apply(new ColumnReaderTypeVisitor()));
        Assert.Equal(new[] { 4, 7, 9 }, ReadPhysical<int>(physical));

        using var labelsPhysical = (ColumnReader<byte[]>)rowGroup.Column(1);
        Span<short> labelDefinitions = stackalloc short[3];
        var labelValues = new byte[3][];
        Assert.Equal(3, labelsPhysical.ReadBatch(3, labelDefinitions, default, labelValues, out var labelValuesRead));
        Assert.Equal(new short[] { 1, 0, 1 }, labelDefinitions.ToArray());
        Assert.Equal(2, labelValuesRead);
        using var labels = rowGroup.Column(1).LogicalReader<string?>();
        Assert.Equal(new string?[] { "alpha", null, "gamma" }, labels.ReadAll(3));
        using var logical = rowGroup.Column(0).LogicalReader();
        var typedLogical = logical.Apply(new Int32LogicalReaderVisitor());
        Assert.Equal(new[] { 4, 7, 9 }, typedLogical.ReadAll(3));
        using var logicalTyped = rowGroup.Column(0).LogicalReader<int>();
        Assert.Same(logicalTyped, logicalTyped.Apply(new Int32LogicalReaderVisitor()));
        using var optional = rowGroup.Column(2);
        var typedOptional = (ColumnReader<int>)optional;
        Span<short> definitions = stackalloc short[3];
        Span<int> values = stackalloc int[3];
        Assert.Equal(3, typedOptional.ReadBatch(3, definitions, default, values, out var valuesRead));
        Assert.Equal(2, valuesRead);
        Assert.Equal(new short[] { 1, 0, 1 }, definitions.ToArray());
        Assert.Equal(new[] { 10, 30 }, values[..(int)valuesRead].ToArray());
        Assert.False(optional.HasNext);
        using var optionalLogical = rowGroup.Column(2).LogicalReader();
        Assert.Equal(new int?[] { 10, null, 30 },
            optionalLogical.Apply(new NullableInt32LogicalReaderVisitor()).ReadAll(3));
    }

    [Fact]
    public void ReadsLogicalTemporalDecimalUuidAndBinaryColumns()
    {
        using var output = new MemoryStream();
        var timestamp = new DateTime(2024, 2, 3, 4, 5, 6, DateTimeKind.Utc).AddTicks(1230);
        var guid = Guid.Parse("d4f2ab31-6534-4e99-8b19-4c142672e50a");
        using (var writer = new ParquetFileWriter(output, new Column[]
               {
                   new Column<DateTime>("timestamp"),
                   new Column<DateOnly>("date"),
                   new Column<decimal>("amount", LogicalType.Decimal(precision: 12, scale: 2)),
                   new Column<Guid>("id"),
                   new Column<byte[]>("payload"),
                   new Column<TimeSpan>("duration")
               }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<DateTime>().WriteBatch(new[] { timestamp });
            group.NextColumn().LogicalWriter<DateOnly>().WriteBatch(new[] { new DateOnly(2024, 2, 3) });
            group.NextColumn().LogicalWriter<decimal>().WriteBatch(new[] { 1234.56m });
            group.NextColumn().LogicalWriter<Guid>().WriteBatch(new[] { guid });
            group.NextColumn().LogicalWriter<byte[]>().WriteBatch(new[] { new byte[] { 0, 1, 255 } });
            group.NextColumn().LogicalWriter<TimeSpan>().WriteBatch(new[] { TimeSpan.FromTicks(9876540) });
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()));
        using var rowGroup = reader.RowGroup(0);
        using var timestamps = rowGroup.Column(0).LogicalReader<DateTime>();
        Assert.Equal(timestamp, Assert.Single(timestamps.ReadAll(1)));
        using var dates = rowGroup.Column(1).LogicalReader<DateOnly>();
        Assert.Equal(new DateOnly(2024, 2, 3), Assert.Single(dates.ReadAll(1)));
        using var amounts = rowGroup.Column(2).LogicalReader<decimal>();
        Assert.Equal(1234.56m, Assert.Single(amounts.ReadAll(1)));
        using var ids = rowGroup.Column(3).LogicalReader<Guid>();
        Assert.Equal(guid, Assert.Single(ids.ReadAll(1)));
        using var payloads = rowGroup.Column(4).LogicalReader<byte[]>();
        Assert.Equal(new byte[] { 0, 1, 255 }, Assert.Single(payloads.ReadAll(1)));
        using var durations = rowGroup.Column(5).LogicalReader<TimeSpan>();
        Assert.Equal(TimeSpan.FromTicks(9876540), Assert.Single(durations.ReadAll(1)));
    }

    [Theory]
    [InlineData(23)]
    [InlineData(24)]
    [InlineData(25)]
    [InlineData(26)]
    [InlineData(27)]
    [InlineData(28)]
    public void HighScaleDecimalsPreserveExactValues(int scale)
    {
        var values = new decimal?[]
        {
            null, -1m, 0m, 1m, new decimal(1, 0, 0, false, (byte)scale),
            new decimal(-1, -1, -1, false, (byte)scale), null
        };
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output,
                   new Column[] { new Column<decimal?>("value", LogicalType.Decimal(29, scale)) }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            using var column = group.NextColumn().LogicalWriter<decimal?>();
            column.WriteBatch(values);
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()));
        using var rowGroup = reader.RowGroup(0);
        using var logical = rowGroup.Column(0).LogicalReader<decimal?>();
        Assert.Equal(values, logical.ReadAll(values.Length));
    }

    [Fact]
    public void LogicalReadConvertersPreserveNullSlotsAndConvertSupportedValues()
    {
        Span<DateOnly?> dates = stackalloc DateOnly?[3];
        LogicalRead.ConvertDateOnly(new[] { 0, 1 }, new short[] { 1, 0, 1 }, dates, 1);
        Assert.Equal(new DateOnly(1970, 1, 1), dates[0]);
        Assert.Null(dates[1]);
        Assert.Equal(new DateOnly(1970, 1, 2), dates[2]);

        Span<short?> narrow = stackalloc short?[3];
        LogicalRead.ConvertInt16(new[] { 12, -7 }, new short[] { 1, 0, 1 }, narrow, 1);
        Assert.Equal((short)12, narrow[0]);
        Assert.Null(narrow[1]);
        Assert.Equal((short)-7, narrow[2]);

        Span<DateTime> timestamps = stackalloc DateTime[1];
        LogicalRead.ConvertDateTimeMicros(new long[] { 1 }, timestamps, DateTimeKind.Utc);
        Assert.Equal(DateTime.UnixEpoch.AddTicks(10), timestamps[0]);
        Assert.Equal(DateOnly.FromDateTime(DateTime.UnixEpoch), LogicalRead.ToDateOnly(0));
        Assert.Equal(TimeSpan.FromTicks(10), LogicalRead.ToTimeSpanMicros(1));
    }

    [Fact]
    public void LogicalReadConverterFactoryBuildsDirectAndSchemaAwareConverters()
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output,
                   new Column[] { new Column<int>("id"), new Column<string>("label"), new Column<int?>("optional") },
                   leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 3, 4, 5 });
            group.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "hello", "world", "!" });
            group.NextColumn().LogicalWriter<int?>().WriteBatch(new int?[] { 10, null, 30 });
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()));
        using var rowGroup = reader.RowGroup(0);
        var metadata = rowGroup.MetaData;
        using var idChunk = metadata.GetColumnChunkMetaData(0);
        using var labelChunk = metadata.GetColumnChunkMetaData(1);
        using var optionalChunk = metadata.GetColumnChunkMetaData(2);

        var factory = new LogicalReadConverterFactory();
        var convertLabel = Assert.IsType<LogicalRead<string, byte[]>.Converter>(
            factory.GetConverter<string, byte[]>(reader.FileMetaData.Schema.Column(1), labelChunk));
        var labelDestination = new string[1];
        convertLabel(new[] { TextEncoding.UTF8.GetBytes("hello") }, new short[] { 1 }, labelDestination, 1);
        Assert.Equal("hello", labelDestination[0]);
        var convertInt = Assert.IsType<LogicalRead<int, int>.Converter>(
            factory.GetConverter<int, int>(reader.FileMetaData.Schema.Column(0), idChunk));
        Span<int> intDestination = stackalloc int[1];
        convertInt(new[] { 7 }, new short[] { 1 }, intDestination, 1);
        Assert.Equal(7, intDestination[0]);
        var direct = Assert.IsType<LogicalRead<int, int>.DirectReader>(
            factory.GetDirectReader<int, int>());
        using var physicalReader = rowGroup.Column(0);
        Assert.Equal(1, direct((ColumnReader<int>)physicalReader, intDestination));
        Assert.Equal(3, intDestination[0]);
        var convertOptional = Assert.IsType<LogicalRead<int?, int>.Converter>(
            factory.GetConverter<int?, int>(reader.FileMetaData.Schema.Column(2), optionalChunk));
        Span<int?> optionalDestination = stackalloc int?[3];
        convertOptional(new[] { 10, 30 }, new short[] { 1, 0, 1 }, optionalDestination, 1);
        Assert.Equal(new int?[] { 10, null, 30 }, optionalDestination.ToArray());
        var directOptional = Assert.IsType<LogicalRead<int?, int>.DirectReader>(
            factory.GetDirectReader<int?, int>());
        using var optionalReader = rowGroup.Column(2);
        Assert.Equal(3, directOptional((ColumnReader<int>)optionalReader, optionalDestination));
        Assert.Equal(new int?[] { 10, null, 30 }, optionalDestination.ToArray());
        Assert.Throws<ArgumentNullException>(() => factory.GetConverter<int, int>(null!, idChunk));
        Assert.Throws<ArgumentNullException>(() => factory.GetConverter<int, int>(reader.FileMetaData.Schema.Column(0), null!));
    }

    [Fact]
    public void WriterSupportsBufferedRowGroupsAndIndexedColumnAccessInAnyOrder()
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(
                   output, new Column[] { new Column<int>("id"), new Column<string>("label") }, leaveOpen: true))
        {
            using var group = writer.AppendBufferedRowGroup();
            Assert.True(group.Buffered);
            Assert.Throws<ArgumentOutOfRangeException>(() => group.Column(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => group.Column(2));
            Assert.Throws<ParquetException>(() => group.NextColumn());

            group.Column(1).LogicalWriter<string>().WriteBatch(new[] { "a" });
            group.Column(0).LogicalWriter<int>().WriteBatch(new[] { 11, 12 });
            group.Column(1).LogicalWriter<string>().WriteBatch(new[] { "b" });
            Assert.Equal(2, group.NumRows);
            Assert.True(group.TotalBytesWritten >= 0);
            Assert.True(group.TotalCompressedBytes >= 0);
            group.Close();
            Assert.True(group.TotalBytesWritten > 0);
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()));
        using var rowGroup = reader.RowGroup(0);
        using var ids = rowGroup.Column(0).LogicalReader<int>();
        using var labels = rowGroup.Column(1).LogicalReader<string>();
        Assert.Equal(new[] { 11, 12 }, ids.ReadAll(2));
        Assert.Equal(new[] { "a", "b" }, labels.ReadAll(2));
    }

    [Fact]
    public void WriterAcceptsManagedOutputStreamAdapter()
    {
        using var output = new MemoryStream();
        using (var outputStream = new ParquetSharpRust.IO.OutputStream(output, leaveOpen: true))
        using (var writer = new ParquetFileWriter(
                   outputStream, new Column[] { new Column<int>("id") },
                   Compression.Snappy, keyValueMetadata: null))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 23 });
            writer.Close();
        }

        Assert.True(output.CanWrite);
        using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()));
        Assert.Equal(1, reader.FileMetaData.NumRows);
    }

    [Fact]
    public void ReaderAcceptsRandomAccessFileAdapter()
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[] { new Column<int>("id") }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 31, 32 });
            writer.Close();
        }

        using var input = new MemoryStream(output.ToArray());
        using var randomAccessFile = new ParquetSharpRust.IO.RandomAccessFile(input, leaveOpen: true);
        using var reader = new ParquetFileReader(randomAccessFile);
        Assert.Equal(input.Length, randomAccessFile.Length);
        Span<byte> header = stackalloc byte[4];
        Assert.Equal(4, randomAccessFile.ReadAt(0, header));
        Assert.Equal("PAR1", TextEncoding.ASCII.GetString(header));
        using var properties = ReaderProperties.GetDefaultReaderProperties();
        using var readerWithProperties = new ParquetFileReader(
            randomAccessFile, properties);
        Assert.Equal(2, readerWithProperties.FileMetaData.NumRows);
    }

    [Fact]
    public void EncryptsAndDecryptsColumnDataWithAesGcmAndAadPrefix()
    {
        var key = Enumerable.Range(0, 16).Select(value => (byte)value).ToArray();
        const string aadPrefix = "parquet-sharp-rust-test";
        using var encryptionBuilder = new FileEncryptionPropertiesBuilder(key);
        using var encryption = encryptionBuilder
            .Algorithm(ParquetCipher.AesGcmV1)
            .AadPrefix(aadPrefix)
            .DisableAadPrefixStorage()
            .Build();
        using var writerProperties = new WriterPropertiesBuilder().Encryption(encryption).Build();
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(
                   output,
                   new Column[] { new Column<int>("id"), new Column<string?>("label") },
                   null,
                   writerProperties,
                   leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 17, 29, 41 });
            group.NextColumn().LogicalWriter<string?>().WriteBatch(new string?[] { "alpha", null, "gamma" });
            using var secondGroup = writer.AppendRowGroup();
            secondGroup.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 53, 67 });
            secondGroup.NextColumn().LogicalWriter<string?>().WriteBatch(new string?[] { "delta", "epsilon" });
            writer.Close();
        }

        var bytes = output.ToArray();
        using var readerPropertiesBuilder = new FileDecryptionPropertiesBuilder();
        using var decryption = readerPropertiesBuilder.FooterKey(key).AadPrefix(aadPrefix).Build();
        using var readerProperties = new ReaderProperties { FileDecryptionProperties = decryption };
        using var reader = new ParquetFileReader(new MemoryStream(bytes), readerProperties, leaveOpen: true);
        Assert.Equal(5, reader.FileMetaData.NumRows);
        Assert.Equal(2, reader.FileMetaData.NumRowGroups);
        using var rowGroup = reader.RowGroup(0);
        using var ids = rowGroup.Column(0).LogicalReader<int>();
        using var labels = rowGroup.Column(1).LogicalReader<string?>();
        Assert.Equal(new[] { 17, 29, 41 }, ids.ReadAll(3));
        Assert.Equal(new string?[] { "alpha", null, "gamma" }, labels.ReadAll(3));
        using var secondRowGroup = reader.RowGroup(1);
        using var secondIds = secondRowGroup.Column(0).LogicalReader<int>();
        Assert.Equal(new[] { 53, 67 }, secondIds.ReadAll(2));

        using var referenceDecryptionBuilder = new ParquetSharp.FileDecryptionPropertiesBuilder();
        using var referenceDecryption = referenceDecryptionBuilder
            .FooterKey(key)
            .AadPrefix(aadPrefix)
            .Build();
        using var referenceProperties = ParquetSharp.ReaderProperties.GetDefaultReaderProperties();
        referenceProperties.FileDecryptionProperties = referenceDecryption;
        using var referenceAccess = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(bytes));
        using var referenceReader = new ParquetSharp.ParquetFileReader(referenceAccess, referenceProperties);
        Assert.Equal(5, referenceReader.FileMetaData.NumRows);
        using var referenceGroup = referenceReader.RowGroup(0);
        using var referenceIds = referenceGroup.Column(0).LogicalReader<int>();
        Assert.Equal(new[] { 17, 29, 41 }, referenceIds.ReadAll(3));

        using var wrongKeyDecryption = new FileDecryptionPropertiesBuilder()
            .FooterKey(new byte[16])
            .AadPrefix(aadPrefix)
            .Build();
        using var wrongKeyProperties = new ReaderProperties
        {
            FileDecryptionProperties = wrongKeyDecryption
        };
        Assert.Throws<ParquetException>(() =>
            new ParquetFileReader(new MemoryStream(bytes), wrongKeyProperties, leaveOpen: true));

        using var wrongAadDecryption = new FileDecryptionPropertiesBuilder()
            .FooterKey(key)
            .AadPrefix("different-file")
            .Build();
        using var wrongAadProperties = new ReaderProperties
        {
            FileDecryptionProperties = wrongAadDecryption
        };
        Assert.Throws<ParquetException>(() =>
            new ParquetFileReader(new MemoryStream(bytes), wrongAadProperties, leaveOpen: true));
    }

    [Fact]
    public void EncryptsColumnPagesWithPlaintextFooter()
    {
        var key = Enumerable.Range(1, 32).Select(value => (byte)value).ToArray();
        using var encryption = new FileEncryptionPropertiesBuilder(key)
            .SetPlaintextFooter()
            .Build();
        using var writerProperties = new WriterPropertiesBuilder().Encryption(encryption).Build();
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(
                   output,
                   new Column[] { new Column<int>("id") },
                   null,
                   writerProperties,
                   leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 7, 11 });
            writer.Close();
        }

        var bytes = output.ToArray();
        using var readerWithoutKey = new ParquetFileReader(new MemoryStream(bytes));
        Assert.Equal(2, readerWithoutKey.FileMetaData.NumRows);
        using var decryption = new FileDecryptionPropertiesBuilder().FooterKey(key).Build();
        using var readerProperties = new ReaderProperties { FileDecryptionProperties = decryption };
        using var reader = new ParquetFileReader(new MemoryStream(bytes), readerProperties, leaveOpen: true);
        using var rowGroup = reader.RowGroup(0);
        using var ids = rowGroup.Column(0).LogicalReader<int>();
        Assert.Equal(new[] { 7, 11 }, ids.ReadAll(2));
    }

    [Fact]
    public void EncryptionPreservesLogicalAndBinaryValues()
    {
        var key = Enumerable.Range(0, 16).Select(value => (byte)(value + 9)).ToArray();
        var guid = Guid.Parse("db20c1a1-56f7-4f62-96ed-c7ec0d1158b3");
        var timestamp = new DateTime(2025, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        var bytes = new byte[] { 0, 1, 127, 255 };
        const decimal amount = 1234.56m;
        using var encryption = new FileEncryptionPropertiesBuilder(key).Build();
        using var properties = new WriterPropertiesBuilder().Encryption(encryption).Build();
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(
                   output,
                   new Column[]
                   {
                       new Column<decimal>("amount", LogicalType.Decimal(18, 2)),
                       new Column<Guid>("guid"),
                       new Column<byte[]>("payload"),
                       new Column<DateTime>("timestamp")
                   },
                   null,
                   properties,
                   leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<decimal>().WriteBatch(new[] { amount });
            group.NextColumn().LogicalWriter<Guid>().WriteBatch(new[] { guid });
            group.NextColumn().LogicalWriter<byte[]>().WriteBatch(new[] { bytes });
            group.NextColumn().LogicalWriter<DateTime>().WriteBatch(new[] { timestamp });
            writer.Close();
        }

        using var decryption = new FileDecryptionPropertiesBuilder().FooterKey(key).Build();
        using var readerProperties = new ReaderProperties { FileDecryptionProperties = decryption };
        using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()), readerProperties);
        using var rowGroup = reader.RowGroup(0);
        using var amounts = rowGroup.Column(0).LogicalReader<decimal>();
        using var guids = rowGroup.Column(1).LogicalReader<Guid>();
        using var payloads = rowGroup.Column(2).LogicalReader<byte[]>();
        using var timestamps = rowGroup.Column(3).LogicalReader<DateTime>();
        Assert.Equal(new[] { amount }, amounts.ReadAll(1));
        Assert.Equal(new[] { guid }, guids.ReadAll(1));
        Assert.Equal(new[] { bytes }, payloads.ReadAll(1));
        Assert.Equal(new[] { timestamp }, timestamps.ReadAll(1));
    }

    [Fact]
    public void EncryptionBuildersValidateKeysAndRejectUnsupportedCipher()
    {
        Assert.Throws<ArgumentException>(() => new FileEncryptionPropertiesBuilder(new byte[24]));
        using var builder = new FileEncryptionPropertiesBuilder(new byte[16]);
        Assert.Throws<NotSupportedException>(() => builder.Algorithm(ParquetCipher.AesGcmCtrV1));
        using var decryptionBuilder = new FileDecryptionPropertiesBuilder();
        Assert.Throws<InvalidOperationException>(() => decryptionBuilder.Build());
    }

    [Fact]
    public void ByteArrayAndReaderCacheConvertUtf8Values()
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[] { new Column<string>("label") }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "alpha" });
            writer.Close();
        }
        using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()));
        using var rowGroup = reader.RowGroup(0);
        using var chunk = rowGroup.MetaData.GetColumnChunkMetaData(0);
        var cache = new ByteArrayReaderCache<ByteArray, string>(chunk);

        var utf8 = TextEncoding.UTF8.GetBytes("alpha");
        var pointer = Marshal.AllocHGlobal(utf8.Length);
        try
        {
            Marshal.Copy(utf8, 0, pointer, utf8.Length);
            var physical = new ByteArray(pointer, utf8.Length);
            Assert.Equal(utf8, LogicalRead.ToByteArray(physical));
            Assert.Equal("alpha", LogicalRead.ToString(physical));
            cache.Add(physical, "alpha");
            Assert.True(cache.IsUsable);
            Assert.True(LogicalRead.IsCacheValid(cache, physical, "alpha"));

            var destination = new string[1];
            LogicalRead.ConvertString(new[] { physical }, new short[] { 1 }, destination, 1, cache);
            Assert.Equal("alpha", destination[0]);
            cache.Clear();
            Assert.False(cache.TryGetValue(physical, out _));
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    private static TValue[] ReadPhysical<TValue>(ColumnReader reader)
    {
        var typed = (ColumnReader<TValue>)reader;
        var values = new TValue[3];
        var rows = typed.ReadBatch(3, values, out var valuesRead);
        Assert.Equal(3, rows);
        Assert.Equal(3, valuesRead);
        return values;
    }

    private sealed class ColumnReaderTypeVisitor : IColumnReaderVisitor<Type>
    {
        public Type OnColumnReader<TValue>(ColumnReader<TValue> columnReader) => columnReader.ElementType;
    }

    private sealed class Int32LogicalReaderVisitor : ILogicalColumnReaderVisitor<LogicalColumnReader<int>>
    {
        public LogicalColumnReader<int> OnLogicalColumnReader<TValue>(LogicalColumnReader<TValue> columnReader) =>
            columnReader as LogicalColumnReader<int>
            ?? throw new InvalidCastException($"Expected an Int32 logical reader, got {typeof(TValue)}.");
    }

    private sealed class NullableInt32LogicalReaderVisitor : ILogicalColumnReaderVisitor<LogicalColumnReader<int?>>
    {
        public LogicalColumnReader<int?> OnLogicalColumnReader<TValue>(LogicalColumnReader<TValue> columnReader) =>
            columnReader as LogicalColumnReader<int?>
            ?? throw new InvalidCastException($"Expected a nullable Int32 logical reader, got {typeof(TValue)}.");
    }

    [Fact]
    public void ReaderPropertiesValidateSettingsAndTrackTemporaryBuffers()
    {
        using var properties = ReaderProperties.GetDefaultReaderProperties();
        using var referenceProperties = ParquetSharp.ReaderProperties.GetDefaultReaderProperties();
        Assert.Equal(16384, properties.BufferSize);
        Assert.Equal(referenceProperties.BufferSize, properties.BufferSize);
        Assert.Equal(referenceProperties.FooterReadSize, properties.FooterReadSize);
        Assert.Equal(referenceProperties.IsBufferedStreamEnabled, properties.IsBufferedStreamEnabled);
        Assert.Equal(referenceProperties.PageChecksumVerification, properties.PageChecksumVerification);
        Assert.Equal(referenceProperties.ThriftContainerSizeLimit, properties.ThriftContainerSizeLimit);
        Assert.Equal(referenceProperties.ThriftStringSizeLimit, properties.ThriftStringSizeLimit);
        Assert.False(properties.IsBufferedStreamEnabled);
        Assert.False(properties.PageChecksumVerification);
        Assert.Throws<ArgumentOutOfRangeException>(() => properties.BufferSize = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => properties.SetFooterReadSize(0));
        Assert.Throws<NotSupportedException>(() => MemoryPool.JemallocMemoryPool());
        Assert.Throws<NotSupportedException>(() => MemoryPool.MimallocMemoryPool());

        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[] { new Column<int>("id") }, leaveOpen: true))
            writer.Close();
        using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()), properties, leaveOpen: true);
        Assert.Equal(0, properties.MemoryPool.BytesAllocated);
        Assert.True(properties.MemoryPool.MaxMemory >= properties.MemoryPool.BytesAllocated);

        properties.SetFooterReadSize(128 * 1024);
        properties.SetThriftContainerSizeLimit(2_000_000);
        properties.SetThriftStringSizeLimit(1024);
        using var customLimitsReader = new ParquetFileReader(new MemoryStream(output.ToArray()), properties, leaveOpen: true);
        Assert.Equal(0, customLimitsReader.FileMetaData.NumRows);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfiguredThriftLimitsAreEnforcedForSeekableAndCallbackReaders(bool callback)
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[] { new Column<int>("id") }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 2 });
            writer.Close();
        }
        var data = output.ToArray();
        using var properties = new ReaderProperties();
        properties.SetThriftStringSizeLimit(1);
        if (callback)
        {
            using var file = new IO.RandomAccessFile(new MemoryStream(data), leaveOpen: true);
            Assert.Throws<ArgumentException>(() => new ParquetFileReader(file, properties));
        }
        else
        {
            Assert.Throws<ArgumentException>(() => new ParquetFileReader(new MemoryStream(data), properties, leaveOpen: true));
        }
        properties.SetThriftStringSizeLimit(1024);
        properties.SetThriftContainerSizeLimit(1);
        if (callback)
        {
            using var file = new IO.RandomAccessFile(new MemoryStream(data), leaveOpen: true);
            Assert.Throws<ArgumentException>(() => new ParquetFileReader(file, properties));
        }
        else
        {
            Assert.Throws<ArgumentException>(() => new ParquetFileReader(new MemoryStream(data), properties, leaveOpen: true));
        }
        properties.SetThriftContainerSizeLimit(16);
        if (callback)
        {
            using var file = new IO.RandomAccessFile(new MemoryStream(data), leaveOpen: true);
            using var reader = new ParquetFileReader(file, properties);
            Assert.Equal(2, reader.FileMetaData.NumRows);
        }
        else
        {
            using var reader = new ParquetFileReader(new MemoryStream(data), properties, leaveOpen: true);
            Assert.Equal(2, reader.FileMetaData.NumRows);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InvalidRandomAccessReadCountsAreRejected(bool pooled)
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[] { new Column<int>("id") }, leaveOpen: true))
            writer.Close();
        using var source = new InvalidReadCountFile(output.ToArray());
        using var properties = new ReaderProperties { BufferSize = pooled ? 32 : 16384 };
        var error = Assert.Throws<IOException>(() => new ParquetFileReader(source, properties));
        Assert.Contains("invalid read count", error.Message);
    }

    private sealed class InvalidReadCountFile(byte[] data) : IO.RandomAccessFile(new MemoryStream(data))
    {
        public override int ReadAt(long position, Span<byte> destination) => destination.Length + 1;
    }

    [Fact]
    public void UnixSpillFileIsOwnerOnlyAndDeletedOnDispose()
    {
        if (!OperatingSystem.IsLinux()) return;
        var path = Path.Combine(Path.GetTempPath(), $"parquetsharprust-security-{Guid.NewGuid():N}.parquet");
        try
        {
            var payload = new byte[65 * 1024 * 1024];
            new Random(42).NextBytes(payload);
            using (var writer = new ParquetFileWriter(path, new Column[] { new Column<byte[]>("data") }, Compression.Uncompressed))
            {
                using var group = writer.AppendRowGroup();
                group.NextColumn().LogicalWriter<byte[]>().WriteBatch(new[] { payload });
                writer.Close();
            }
            using var stream = new SpillObservingStream(File.OpenRead(path));
            var reader = new ParquetFileReader(stream, leaveOpen: true);
            Assert.NotNull(stream.SpillPath);
            Assert.True(File.Exists(stream.SpillPath));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(stream.SpillPath!));
            reader.Dispose();
            Assert.False(File.Exists(stream.SpillPath));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class SpillObservingStream(Stream inner) : Stream
    {
        public string? SpillPath { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            if (SpillPath == null && inner.Position > ParquetFileReader.NonSeekableSpillThresholdBytes)
            {
                SpillPath = Directory.GetFiles(Path.GetTempPath(), "parquetsharprust-stream-*.parquet")
                    .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            }
            return read;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsColumnIndexAndOffsetIndexAcrossPagesDataTypesAndEncryption(bool encrypted)
    {
        var key = Enumerable.Range(1, 16).Select(value => (byte)value).ToArray();
        using var encryption = encrypted
            ? new FileEncryptionPropertiesBuilder(key).Build()
            : null;
        using var builder = new WriterPropertiesBuilder()
            .Compression(Compression.Uncompressed)
            .DisableDictionary()
            .DataPagesize(64)
            .WriteBatchSize(16)
            .EnableWritePageIndex();
        if (encryption != null)
        {
            builder.Encryption(encryption);
        }
        using var writerProperties = builder.Build();

        const int rowCount = 64;
        var ids = Enumerable.Range(0, rowCount).Select(i => i * 10).ToArray();
        var descLongs = Enumerable.Range(0, rowCount).Select(i => (long?)(1000L - i)).ToArray();
        descLongs[0] = null;
        descLongs[5] = null;
        var doubles = Enumerable.Range(0, rowCount).Select(i => i == 2 ? double.NaN : i * 1.5).ToArray();
        var strings = Enumerable.Range(0, rowCount)
            .Select(i => $"val-{i:D3}-padding-bytes-0123456789")
            .ToArray();
        var allNulls = new int?[rowCount];
        var bools = Enumerable.Range(0, rowCount).Select(i => i % 2 == 0).ToArray();

        using var output = new MemoryStream();
        FileMetaData? writerMetadata;
        using (var writer = new ParquetFileWriter(
                   output,
                   new Column[]
                   {
                       new Column<int>("id"),
                       new Column<long?>("desc_long"),
                       new Column<double>("score"),
                       new Column<string?>("label"),
                       new Column<int?>("all_null"),
                       new Column<bool>("flag")
                   },
                   null,
                   writerProperties,
                   leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>(bufferLength: 16).WriteBatch(ids);
            group.NextColumn().LogicalWriter<long?>(bufferLength: 16).WriteBatch(descLongs);
            group.NextColumn().LogicalWriter<double>(bufferLength: 16).WriteBatch(doubles);
            group.NextColumn().LogicalWriter<string?>(bufferLength: 16).WriteBatch(strings);
            group.NextColumn().LogicalWriter<int?>(bufferLength: 16).WriteBatch(allNulls);
            group.NextColumn().LogicalWriter<bool>(bufferLength: 16).WriteBatch(bools);
            writer.Close();
            writerMetadata = writer.FileMetaData;
        }

        Assert.NotNull(writerMetadata);
        using var decryption = encrypted
            ? new FileDecryptionPropertiesBuilder().FooterKey(key).Build()
            : null;
        using var readerProperties = new ReaderProperties { FileDecryptionProperties = decryption };
        using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()), readerProperties);
        Assert.True(writerMetadata!.Equals(reader.FileMetaData));

        using var rowGroup = reader.RowGroup(0);
        var rowGroupMeta = rowGroup.MetaData;

        // Column 0: int (ASCENDING, multiple pages, no nulls)
        using var col0Meta = rowGroupMeta.GetColumnChunkMetaData(0);
        Assert.True(col0Meta.ColumnIndexOffset > 0);
        Assert.True(col0Meta.ColumnIndexLength > 0);
        Assert.True(col0Meta.OffsetIndexOffset > 0);
        Assert.True(col0Meta.OffsetIndexLength > 0);

        var col0Index = Assert.IsType<ColumnIndex<int>>(rowGroup.GetColumnIndex(0));
        Assert.Equal(PhysicalType.Int32, col0Index.PhysicalType);
        Assert.Equal(BoundaryOrder.Ascending, col0Index.BoundaryOrder);
        Assert.True(col0Index.IsSorted);
        Assert.True(col0Index.NumPages >= 2);
        Assert.All(col0Index.NullPages, isNull => Assert.False(isNull));
        Assert.True(col0Index.HasNullCounts);
        Assert.All(col0Index.NullCounts!, count => Assert.Equal(0L, count));
        Assert.Equal(0, col0Index.MinValues[0]);
        Assert.Equal((rowCount - 1) * 10, col0Index.MaxValues[^1]);
        Assert.Equal(col0Index.MinValues[0], col0Index.GetMinValue(0));
        Assert.Equal(col0Index.MaxValues[^1], col0Index.GetMaxValue(col0Index.NumPages - 1));
        Assert.True(col0Index.TryGetMinValue(0, out var firstPageMin));
        Assert.Equal(0, firstPageMin);

        var off0Index = Assert.IsType<OffsetIndex>(rowGroup.GetOffsetIndex(0));
        Assert.Equal(col0Index.NumPages, off0Index.NumPages);
        Assert.Equal(col0Index.NumPages, off0Index.PageLocations.Count);
        Assert.Equal(0L, off0Index.PageLocations[0].FirstRowIndex);
        for (var p = 1; p < off0Index.NumPages; ++p)
        {
            Assert.True(off0Index.PageLocations[p].Offset > off0Index.PageLocations[p - 1].Offset);
            Assert.True(off0Index.PageLocations[p].CompressedPageSize > 0);
            Assert.True(off0Index.PageLocations[p].FirstRowIndex > off0Index.PageLocations[p - 1].FirstRowIndex);
        }

        // Verify parity across reader, RowGroupMetaData, ColumnChunkMetaData, and FileMetaData
        Assert.Equal(col0Index.MinValues, ((ColumnIndex<int>)reader.GetColumnIndex(0, 0)!).MinValues);
        Assert.Equal(col0Index.MaxValues, ((ColumnIndex<int>)col0Meta.ColumnIndex!).MaxValues);
        Assert.Equal(off0Index.PageLocations, reader.GetOffsetIndex(0, 0)!.PageLocations);
        Assert.Equal(off0Index.PageLocations, col0Meta.OffsetIndex!.PageLocations);
        Assert.Equal(off0Index.PageLocations, reader.FileMetaData.RowGroup(0).GetOffsetIndex(0)!.PageLocations);

        // Column 1: long? (DESCENDING, with nulls and definition level histograms)
        var col1Index = Assert.IsType<ColumnIndex<long>>(rowGroup.GetColumnIndex(1));
        Assert.Equal(PhysicalType.Int64, col1Index.PhysicalType);
        Assert.Equal(BoundaryOrder.Descending, col1Index.BoundaryOrder);
        Assert.True(col1Index.IsSorted);
        Assert.Equal(2L, col1Index.NullCounts!.Sum());
        Assert.Equal(2L, Enumerable.Range(0, col1Index.NumPages).Sum(p => col1Index.GetNullCount(p) ?? 0L));
        if (col1Index.DefinitionLevelHistograms != null)
        {
            var page0Hist = col1Index.GetDefinitionLevelHistogram(0);
            Assert.NotNull(page0Hist);
            Assert.Equal(2, page0Hist!.Count);
        }

        // Column 2: double (with NaN count)
        var col2Index = Assert.IsType<ColumnIndex<double>>(rowGroup.GetColumnIndex(2));
        Assert.Equal(PhysicalType.Double, col2Index.PhysicalType);
        Assert.NotNull(col2Index.NanCounts);
        Assert.Equal(1L, col2Index.NanCounts!.Sum());
        Assert.Equal(1L, col2Index.GetNanCount(0));

        // Column 3: string? (BYTE_ARRAY with unencoded byte array data bytes)
        var col3Index = Assert.IsType<ColumnIndex<byte[]>>(rowGroup.GetColumnIndex(3));
        Assert.Equal(PhysicalType.ByteArray, col3Index.PhysicalType);
        Assert.Equal(BoundaryOrder.Ascending, col3Index.BoundaryOrder);
        Assert.False(col3Index.IsNullPage(0));
        Assert.Equal("val-000-padding-bytes-0123456789", TextEncoding.UTF8.GetString(col3Index.GetMinValue(0)));
        Assert.Equal("val-063-padding-bytes-0123456789", TextEncoding.UTF8.GetString(col3Index.GetMaxValue(col3Index.NumPages - 1)));

        var off3Index = Assert.IsType<OffsetIndex>(rowGroup.GetOffsetIndex(3));
        if (off3Index.UnencodedByteArrayDataBytes != null)
        {
            Assert.Equal(off3Index.NumPages, off3Index.UnencodedByteArrayDataBytes.Count);
            Assert.All(off3Index.UnencodedByteArrayDataBytes, bytes => Assert.True(bytes > 0));
        }

        // Column 4: int? (all-null page)
        var col4Index = Assert.IsType<ColumnIndex<int>>(rowGroup.GetColumnIndex(4));
        Assert.Equal(PhysicalType.Int32, col4Index.PhysicalType);
        Assert.True(col4Index.IsNullPage(0));
        Assert.Equal(default, col4Index.MinValues[0]);
        Assert.Equal(default, col4Index.MaxValues[0]);
        Assert.Null(col4Index.MinValuesUntyped[0]);
        Assert.Null(col4Index.MaxValuesUntyped[0]);
        Assert.False(col4Index.TryGetMinValue(0, out _));
        Assert.False(col4Index.TryGetMaxValue(0, out _));
        Assert.Throws<InvalidOperationException>(() => col4Index.GetMinValue(0));
        Assert.Throws<InvalidOperationException>(() => col4Index.GetMaxValue(0));
        Assert.Equal(rowCount, col4Index.NullCounts!.Sum());

        // Column 5: bool
        var col5Index = Assert.IsType<ColumnIndex<bool>>(rowGroup.GetColumnIndex(5));
        Assert.Equal(PhysicalType.Boolean, col5Index.PhysicalType);
        Assert.False(col5Index.GetMinValue(0));
        Assert.True(col5Index.GetMaxValue(0));
    }

    [Fact]
    public void SelectiveAndDisabledPageIndexesReturnNullWhenAbsent()
    {
        using var properties = new WriterPropertiesBuilder()
            .DisableWritePageIndex()
            .EnableWritePageIndex("indexed")
            .Build();
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(
                   output,
                   new Column[] { new Column<int>("indexed"), new Column<int>("unindexed") },
                   null,
                   properties,
                   leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 10, 20, 30 });
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 40, 50, 60 });
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()));
        using var rowGroup = reader.RowGroup(0);
        using var indexedChunk = rowGroup.MetaData.GetColumnChunkMetaData(0);
        using var unindexedChunk = rowGroup.MetaData.GetColumnChunkMetaData(1);

        Assert.NotNull(indexedChunk.ColumnIndexOffset);
        Assert.NotNull(indexedChunk.ColumnIndexLength);
        Assert.NotNull(indexedChunk.OffsetIndexOffset);
        Assert.NotNull(indexedChunk.OffsetIndexLength);
        Assert.NotNull(rowGroup.GetColumnIndex(0));
        Assert.NotNull(rowGroup.GetOffsetIndex(0));

        Assert.Null(unindexedChunk.ColumnIndexOffset);
        Assert.Null(unindexedChunk.ColumnIndexLength);
        Assert.Null(unindexedChunk.OffsetIndexOffset);
        Assert.Null(unindexedChunk.OffsetIndexLength);
        Assert.Null(unindexedChunk.ColumnIndex);
        Assert.Null(unindexedChunk.OffsetIndex);
        Assert.Null(rowGroup.GetColumnIndex(1));
        Assert.Null(rowGroup.GetOffsetIndex(1));

        Assert.Throws<ArgumentOutOfRangeException>(() => rowGroup.GetColumnIndex(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => rowGroup.GetColumnIndex(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => rowGroup.GetOffsetIndex(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => rowGroup.GetOffsetIndex(2));
    }

    [Fact]
    public void PathAndNonSeekableStreamReadersSupportConcurrentPositionalReads()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"psr-reader-test-{Guid.NewGuid():N}.parquet");
        try
        {
            var col0 = Enumerable.Range(0, 500).ToArray();
            var col1 = Enumerable.Range(0, 500).Select(i => (long)i * 100L).ToArray();
            var col2 = Enumerable.Range(0, 500).Select(i => $"row-{i:D4}").ToArray();
            var col3 = Enumerable.Range(0, 500).Select(i => i * 0.25).ToArray();

            using (var writer = new ParquetFileWriter(
                       tempPath,
                       new Column[]
                       {
                           new Column<int>("c0"),
                           new Column<long>("c1"),
                           new Column<string>("c2"),
                           new Column<double>("c3")
                       }))
            {
                using var rg = writer.AppendRowGroup();
                rg.NextColumn().LogicalWriter<int>().WriteBatch(col0);
                rg.NextColumn().LogicalWriter<long>().WriteBatch(col1);
                rg.NextColumn().LogicalWriter<string>().WriteBatch(col2);
                rg.NextColumn().LogicalWriter<double>().WriteBatch(col3);
                writer.Close();
            }

            using (var pathReader = new ParquetFileReader(tempPath))
            {
                Assert.Equal(0L, pathReader.GetMetricsSnapshot().ManagedStreamBytesRead);
                System.Threading.Tasks.Parallel.For(0, 16, iteration =>
                {
                    using var rg = pathReader.RowGroup(0);
                    var cIdx = iteration % 4;
                    switch (cIdx)
                    {
                        case 0:
                            Assert.Equal(col0, rg.Column(0).LogicalReader<int>().ReadAll(500));
                            break;
                        case 1:
                            Assert.Equal(col1, rg.Column(1).LogicalReader<long>().ReadAll(500));
                            break;
                        case 2:
                            Assert.Equal(col2, rg.Column(2).LogicalReader<string>().ReadAll(500));
                            break;
                        case 3:
                            Assert.Equal(col3, rg.Column(3).LogicalReader<double>().ReadAll(500));
                            break;
                    }
                });
                Assert.Equal(0L, pathReader.GetMetricsSnapshot().ManagedStreamBytesRead);
            }

            var rawBytes = File.ReadAllBytes(tempPath);
            using var nonSeekable = new NonSeekableReadStream(rawBytes);
            using var streamReader = new ParquetFileReader(nonSeekable);
            Assert.Equal(rawBytes.LongLength, streamReader.GetMetricsSnapshot().ManagedStreamBytesRead);
            using var streamRg = streamReader.RowGroup(0);
            Assert.Equal(col0, streamRg.Column(0).LogicalReader<int>().ReadAll(500));
            Assert.Equal(col2, streamRg.Column(2).LogicalReader<string>().ReadAll(500));
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Fact]
    public void BinaryColumnReaderAndLogicalSpanBatchHandlePartialSlicesSkipAndCustomFactory()
    {
        const int rowCount = 64;
        var ints = Enumerable.Range(0, rowCount).Select(i => i * 3).ToArray();
        var nullableLongs = Enumerable.Range(0, rowCount).Select(i => i % 4 == 0 ? (long?)null : i * 100L).ToArray();
        var strings = Enumerable.Range(0, rowCount).Select(i => i % 7 == 0 ? string.Empty : $"item_{i}").ToArray();
        var nullableStrings = Enumerable.Range(0, rowCount).Select(i => i % 5 == 0 ? null : $"opt_{i}").ToArray();
        var decimals = Enumerable.Range(0, rowCount).Select(i => (decimal)(i - 30) * 1.25m).ToArray();
        var nullableDecimals = Enumerable.Range(0, rowCount).Select(i => i % 3 == 0 ? (decimal?)null : (i - 10) * 0.125m).ToArray();
        var guids = Enumerable.Range(0, rowCount).Select(i => new Guid(i, (short)i, 1, 2, 3, 4, 5, 6, 7, 8, 9)).ToArray();
        var halves = Enumerable.Range(0, rowCount).Select(i => (Half)(i * 0.5f)).ToArray();

        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(
                   output,
                   new Column[]
                   {
                       new Column<int>("ints"),
                       new Column<long?>("nullable_longs"),
                       new Column<string>("strings"),
                       new Column<string?>("nullable_strings"),
                       new Column<decimal>("decimals", LogicalType.Decimal(18, 2)),
                       new Column<decimal?>("nullable_decimals", LogicalType.Decimal(29, 3)),
                       new Column<Guid>("guids"),
                       new Column<Half>("halves")
                   },
                   leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.NextColumn().LogicalWriter<int>().WriteBatch(ints);
            rg.NextColumn().LogicalWriter<long?>().WriteBatch(nullableLongs);
            rg.NextColumn().LogicalWriter<string>().WriteBatch(strings);
            rg.NextColumn().LogicalWriter<string?>().WriteBatch(nullableStrings);
            rg.NextColumn().LogicalWriter<decimal>().WriteBatch(decimals);
            rg.NextColumn().LogicalWriter<decimal?>().WriteBatch(nullableDecimals);
            rg.NextColumn().LogicalWriter<Guid>().WriteBatch(guids);
            rg.NextColumn().LogicalWriter<Half>().WriteBatch(halves);
            writer.Close();
        }

        var parquetBytes = output.ToArray();
        using (var reader = new ParquetFileReader(new MemoryStream(parquetBytes)))
        {
            using var rg = reader.RowGroup(0);

            // Partial ReadBatch + Skip on required int column
            using (var c0 = rg.Column(0).LogicalReader<int>())
            {
                Span<int> first10 = stackalloc int[10];
                Assert.Equal(10, c0.ReadBatch(first10));
                Assert.Equal(ints.Take(10).ToArray(), first10.ToArray());
                Assert.Equal(20, c0.Skip(20));
                var remaining = c0.ReadAll(rowCount);
                Assert.Equal(ints.Skip(30).ToArray(), remaining);
                Assert.False(c0.HasNext);
            }

            // Partial ReadBatch + Skip on nullable long? column
            using (var c1 = rg.Column(1).LogicalReader<long?>())
            {
                var first15 = new long?[15];
                Assert.Equal(15, c1.ReadBatch(first15.AsSpan()));
                Assert.Equal(nullableLongs.Take(15).ToArray(), first15);
                Assert.Equal(10, c1.Skip(10));
                var remaining = c1.ReadAll(rowCount);
                Assert.Equal(nullableLongs.Skip(25).ToArray(), remaining);
                Assert.False(c1.HasNext);
            }

            // Required and nullable strings (including empty strings)
            using (var c2 = rg.Column(2).LogicalReader<string>())
            {
                Assert.Equal(strings, c2.ReadAll(rowCount));
            }
            using (var c3 = rg.Column(3).LogicalReader<string?>())
            {
                Assert.Equal(nullableStrings, c3.ReadAll(rowCount));
            }

            // Decimals (Int64 and FixedLenByteArray) + Guids + Halves
            using (var c4 = rg.Column(4).LogicalReader<decimal>())
            {
                Assert.Equal(decimals, c4.ReadAll(rowCount));
            }
            using (var c5 = rg.Column(5).LogicalReader<decimal?>())
            {
                Assert.Equal(nullableDecimals, c5.ReadAll(rowCount));
            }
            using (var c6 = rg.Column(6).LogicalReader<Guid>())
            {
                Assert.Equal(guids, c6.ReadAll(rowCount));
            }
            using (var c7 = rg.Column(7).LogicalReader<Half>())
            {
                Assert.Equal(halves, c7.ReadAll(rowCount));
            }

            // Reading nullable column with nulls into non-nullable TElement throws ParquetException
            using (var nonNullReader = rg.Column(1).LogicalReaderOverride<long>())
            {
                Assert.Throws<ParquetException>(() => nonNullReader.ReadAll(rowCount));
            }
        }

        // Custom LogicalReadConverterFactory should be invoked by LogicalColumnReader.ReadBatch
        using (var customReader = new ParquetFileReader(
                   new MemoryStream(parquetBytes))
               {
                   LogicalReadConverterFactory = new DoublingIntConverterFactory()
               })
        {
            using var rg = customReader.RowGroup(0);
            using var c0 = rg.Column(0).LogicalReader<int>();
            Assert.Equal(ints.Select(x => x * 2).ToArray(), c0.ReadAll(rowCount));
        }
    }

    private sealed class DoublingIntConverterFactory : LogicalReadConverterFactory
    {
        public override Delegate GetConverter<TLogical, TPhysical>(
            ColumnDescriptor columnDescriptor,
            ColumnChunkMetaData columnChunkMetaData)
        {
            if (typeof(TLogical) == typeof(int) && typeof(TPhysical) == typeof(int))
            {
                return (LogicalRead<int, int>.Converter)((
                    ReadOnlySpan<int> src,
                    ReadOnlySpan<short> _,
                    Span<int> dst,
                    short __) =>
                {
                    for (var i = 0; i < src.Length; ++i)
                    {
                        dst[i] = src[i] * 2;
                    }
                });
            }
            return base.GetConverter<TLogical, TPhysical>(columnDescriptor, columnChunkMetaData);
        }
    }

    private sealed class NonSeekableReadStream : Stream
    {
        private readonly MemoryStream _inner;
        public NonSeekableReadStream(byte[] bytes) => _inner = new MemoryStream(bytes, writable: false);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }

    private sealed class DisposedStream : MemoryStream
    {
        public DisposedStream() => Dispose();
    }
}
