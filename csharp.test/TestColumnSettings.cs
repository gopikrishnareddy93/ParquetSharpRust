using System;
using System.IO;
using System.Linq;
using System.Text;
using ParquetSharpRust.Schema;
using Xunit;

namespace ParquetSharpRust.Test;

public sealed class TestColumnSettings
{
    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("a.")]
    [InlineData(".a..b.")]
    [InlineData("parent.child")]
    [InlineData("caf\u00e9.\u03bb")]
    public void ColumnPathMatchesReleasedReference(string text)
    {
        using var ours = new ColumnPath(dotString: text);
        using var reference = new ParquetSharp.Schema.ColumnPath(dotString: text);
        Assert.Equal(reference.ToDotVector(), ours.ToDotVector());
        Assert.Equal(reference.ToDotString(), ours.ToDotString());
        Assert.Equal(reference.ToString(), ours.ToString());
        using var extended = ours.Extend(nodeName: "literal.dot");
        using var referenceExtended = reference.Extend(nodeName: "literal.dot");
        Assert.Equal(referenceExtended.ToDotVector(), extended.ToDotVector());
        Assert.Equal(referenceExtended.ToDotString(), extended.ToDotString());
        Assert.Equal(reference.ToDotVector(), ours.ToDotVector());
    }

    [Fact]
    public void VectorPathsOwnTheirSegmentsAndRejectInvalidInput()
    {
        var vector = new[] { "literal.dot", "", "\u03bb" };
        using var ours = new ColumnPath(dotVector: vector);
        using var reference = new ParquetSharp.Schema.ColumnPath(dotVector: vector);
        vector[0] = "changed";
        Assert.Equal(reference.ToDotVector(), ours.ToDotVector());
        var returned = ours.ToDotVector();
        returned[0] = "changed again";
        Assert.Equal(reference.ToDotVector(), ours.ToDotVector());
        using var empty = new ColumnPath(Array.Empty<string>());
        using var referenceEmpty = new ParquetSharp.Schema.ColumnPath(Array.Empty<string>());
        Assert.Equal(referenceEmpty.ToDotVector(), empty.ToDotVector());
        Assert.Equal(referenceEmpty.ToString(), empty.ToString());
        Assert.Throws<ArgumentNullException>(() => new ColumnPath((string)null!));
        Assert.Throws<ArgumentNullException>(() => new ColumnPath((string[])null!));
        Assert.Throws<ArgumentNullException>(() => new ColumnPath(new string[] { null! }));
        Assert.Throws<ArgumentException>(() => new ColumnPath("a\0b"));
        Assert.Throws<EncoderFallbackException>(() => new ColumnPath("\ud800"));
        Assert.Throws<ArgumentNullException>(() => ours.Extend(null!));
        ours.Dispose();
        ours.Dispose();
        Assert.Throws<ObjectDisposedException>(() => ours.ToDotString());
        Assert.Throws<ObjectDisposedException>(() => ours.ToDotVector());
        Assert.Throws<ObjectDisposedException>(() => ours.Extend("child"));
    }

    [Fact]
    public void OverridesAndQueriesMatchReleasedReferenceAndRemainSnapshots()
    {
        using var path = new ColumnPath(new[] { "literal.dot" });
        using var alias = new ColumnPath(new[] { "literal", "dot" });
        using var other = new ColumnPath("other");
        using var referencePath = new ParquetSharp.Schema.ColumnPath(new[] { "literal.dot" });
        using var referenceAlias = new ParquetSharp.Schema.ColumnPath("literal.dot");
        using var referenceOther = new ParquetSharp.Schema.ColumnPath("other");
        using var builder = new WriterPropertiesBuilder();
        using var referenceBuilder = new ParquetSharp.WriterPropertiesBuilder();
        Assert.Same(builder, builder.Compression(path: "literal.dot", codec: Compression.Gzip));
        builder.CompressionLevel(path: path, compressionLevel: 7).DisableDictionary(path: "literal.dot")
            .EnableDictionary(path: alias).DisableStatistics(path: path).EnableStatistics(path: "literal.dot");
        referenceBuilder.Compression(path: "literal.dot", codec: ParquetSharp.Compression.Gzip)
            .CompressionLevel(path: referencePath, compressionLevel: 7).DisableDictionary(path: "literal.dot")
            .EnableDictionary(path: referenceAlias).DisableStatistics(path: referencePath).EnableStatistics(path: "literal.dot");
        // Global setters never erase explicit column overrides, even when called later.
        builder.Compression(codec: Compression.Zstd).CompressionLevel(compressionLevel: 3).DisableDictionary().DisableStatistics();
        referenceBuilder.Compression(codec: ParquetSharp.Compression.Zstd).CompressionLevel(compressionLevel: 3)
            .DisableDictionary().DisableStatistics();
        using var first = builder.Build();
        using var referenceFirst = referenceBuilder.Build();
        AssertQueries(referenceFirst, referencePath, first, path);
        AssertQueries(referenceFirst, referenceAlias, first, alias);
        AssertQueries(referenceFirst, referenceOther, first, other);
        Assert.Equal(Compression.Gzip, first.Compression(alias));
        Assert.Equal(7, first.CompressionLevel(alias));
        builder.Compression(path: path, codec: Compression.Zstd).CompressionLevel(path: "literal.dot", compressionLevel: 9)
            .DisableDictionary(path: alias).EnableStatistics(path: alias).DisableStatistics(path: "literal.dot")
            .EnableDictionary(path: "other").EnableStatistics(path: other);
        referenceBuilder.Compression(path: referencePath, codec: ParquetSharp.Compression.Zstd)
            .CompressionLevel(path: "literal.dot", compressionLevel: 9).DisableDictionary(path: referenceAlias)
            .EnableStatistics(path: referenceAlias).DisableStatistics(path: "literal.dot")
            .EnableDictionary(path: "other").EnableStatistics(path: referenceOther);
        using var second = builder.Build();
        using var referenceSecond = referenceBuilder.Build();
        AssertQueries(referenceSecond, referencePath, second, path);
        AssertQueries(referenceSecond, referenceOther, second, other);
        Assert.Equal(Compression.Gzip, first.Compression(path));
        Assert.Equal(7, first.CompressionLevel(path));
        Assert.True(first.DictionaryEnabled(path));
        Assert.True(first.StatisticsEnabled(path));
        // The released native builder shares codec-level objects across builds.
        Assert.Equal(9, referenceFirst.CompressionLevel(referencePath));
        AssertQueries(referenceFirst, referenceOther, first, other);
        path.Dispose();
        using var afterDisposal = builder.Build();
        Assert.Equal(Compression.Zstd, afterDisposal.Compression(alias));
        Assert.Equal(9, afterDisposal.CompressionLevel(alias));
    }

    [Fact]
    public void DefaultsInheritanceAndValidationAreExplicit()
    {
        using var path = new ColumnPath("text");
        using var referencePath = new ParquetSharp.Schema.ColumnPath("text");
        using var defaults = WriterProperties.GetDefaultWriterProperties();
        using var reference = ParquetSharp.WriterProperties.GetDefaultWriterProperties();
        Assert.Equal((int)reference.Compression(referencePath), (int)defaults.Compression(path));
        Assert.Equal(reference.CompressionLevel(referencePath), defaults.CompressionLevel(path));
        Assert.Equal(reference.StatisticsEnabled(referencePath), defaults.StatisticsEnabled(path));
        Assert.True(reference.DictionaryEnabled(referencePath));
        Assert.False(defaults.DictionaryEnabled(path)); // Automatic type selection needs a writer schema.
        using var builder = new WriterPropertiesBuilder().Compression(Compression.Gzip).CompressionLevel(8)
            .Compression("text", Compression.Zstd);
        using var inherited = builder.Build();
        Assert.Equal(8, inherited.CompressionLevel(path));
        Assert.Equal(Compression.Zstd, inherited.Compression(path));
        Assert.Throws<ArgumentException>(() => new WriterPropertiesBuilder().CompressionLevel("missing", 1).Build());
        Assert.Throws<ArgumentOutOfRangeException>(() => new WriterPropertiesBuilder()
            .Compression("missing", Compression.Gzip).CompressionLevel("missing", 10).Build());
        Assert.Throws<ArgumentOutOfRangeException>(() => new WriterPropertiesBuilder()
            .Compression("missing", Compression.Brotli).CompressionLevel("missing", 12).Build());
        Assert.Throws<ArgumentOutOfRangeException>(() => new WriterPropertiesBuilder()
            .Compression("missing", Compression.Zstd).CompressionLevel("missing", 0).Build());
        Assert.Throws<ArgumentException>(() => new WriterPropertiesBuilder()
            .Compression("missing", Compression.Lz4).CompressionLevel("missing", 1).Build());
        Assert.Throws<ArgumentException>(() => builder.Compression("text", Compression.Snappy).Build());
        Assert.Throws<NotSupportedException>(() => builder.Compression("text", Compression.Lz4Hadoop));
        Assert.Throws<NotSupportedException>(() => builder.Compression("text", (Compression)123));
        Assert.Throws<ArgumentNullException>(() => builder.EnableDictionary((string)null!));
        Assert.Throws<ArgumentNullException>(() => builder.DisableStatistics((ColumnPath)null!));
        Assert.Throws<ArgumentException>(() => builder.Compression("bad\0path", Compression.Gzip));
        Assert.Throws<EncoderFallbackException>(() => builder.EnableStatistics("\ud800"));
        Assert.Throws<ArgumentNullException>(() => defaults.Compression(null!));
        path.Dispose();
        Assert.Throws<ObjectDisposedException>(() => builder.EnableDictionary(path));
        Assert.Throws<ObjectDisposedException>(() => defaults.StatisticsEnabled(path));
    }

    [Fact]
    public void EncodingOverridesAndQueriesMatchReference()
    {
        using var vectorPath = new ColumnPath(new[] { "literal.dot" });
        using var otherPath = new ColumnPath("other");
        using var alpPath = new ColumnPath("alp");
        using var referenceVectorPath = new ParquetSharp.Schema.ColumnPath(new[] { "literal.dot" });
        using var referenceOtherPath = new ParquetSharp.Schema.ColumnPath("other");
        using var builder = new WriterPropertiesBuilder().Encoding(Encoding.DeltaBinaryPacked)
            .Encoding(vectorPath, Encoding.DeltaByteArray).Encoding("other", Encoding.ByteStreamSplit)
            .Encoding(alpPath, Encoding.Alp);
        using var referenceBuilder = new ParquetSharp.WriterPropertiesBuilder()
            .Encoding((ParquetSharp.Encoding)Encoding.DeltaBinaryPacked)
            .Encoding(referenceVectorPath, (ParquetSharp.Encoding)Encoding.DeltaByteArray)
            .Encoding("other", ParquetSharp.Encoding.ByteStreamSplit);
        using var properties = builder.Build();
        using var reference = referenceBuilder.Build();
        using var otherProperties = new WriterPropertiesBuilder().Build();
        using var referenceDefaults = new ParquetSharp.WriterPropertiesBuilder().Build();
        Assert.Equal(Enum.GetNames<ParquetSharp.Encoding>(),
            Enum.GetNames<Encoding>().Where(name => name != nameof(Encoding.Alp)).ToArray());
        foreach (var value in Enum.GetValues<Encoding>())
        {
            if (value == Encoding.Alp)
            {
                Assert.Equal(10, (int)value);
                continue;
            }
            if (value == Encoding.Undefined)
            {
                Assert.Equal(11, (int)value);
                continue;
            }
            Assert.Equal((int)Enum.Parse<ParquetSharp.Encoding>(value.ToString()), (int)value);
        }
        Assert.Equal((int)reference.Encoding(referenceVectorPath), (int)properties.Encoding(vectorPath));
        Assert.Equal((int)reference.Encoding(referenceOtherPath), (int)properties.Encoding(otherPath));
        Assert.Equal(Encoding.Alp, properties.Encoding(alpPath));
        Assert.Equal((int)referenceDefaults.Encoding(referenceOtherPath), (int)otherProperties.Encoding(otherPath));
        Assert.Throws<ArgumentException>(() => builder.Encoding(Encoding.RleDictionary));
        Assert.Throws<ArgumentException>(() => builder.Encoding("other", Encoding.PlainDictionary));
        Assert.Throws<NotSupportedException>(() => builder.Encoding(Encoding.BitPacked));
        Assert.Throws<NotSupportedException>(() => builder.Encoding(Encoding.Undefined));
        Assert.Throws<NotSupportedException>(() => builder.Encoding((Encoding)1234));
    }

    [Fact]
    public void AlpEncodingWritesReadsAndExposesMetadataGloballyAndPerColumn()
    {
        var floats = Enumerable.Range(0, 1024)
            .Select(index => index % 17 == 0 ? float.NaN : (index - 512) * 0.125f)
            .ToArray();
        var nullableFloats = Enumerable.Range(0, 1024)
            .Select(index => index % 11 == 0 ? (float?)null : index * 1.5f)
            .ToArray();
        var doubles = Enumerable.Range(0, 1024)
            .Select(index => index % 19 == 0 ? double.PositiveInfinity : (index - 256) * 0.01)
            .ToArray();
        var nullableDoubles = Enumerable.Range(0, 1024)
            .Select(index => index % 13 == 0 ? (double?)null : -index * 0.25)
            .ToArray();

        // 1. Global ALP encoding for FLOAT and DOUBLE columns
        using (var globalProperties = new WriterPropertiesBuilder()
            .DisableDictionary()
            .Encoding(Encoding.Alp)
            .Build())
        {
            Assert.Equal(Encoding.Alp, globalProperties.Encoding(new ColumnPath("f32")));
            Assert.Equal(Encoding.Alp, globalProperties.Encoding(new ColumnPath("f64")));

            using var output = new MemoryStream();
            using (var writer = new ParquetFileWriter(output, new Column[]
            {
                new Column<float>("f32"),
                new Column<float?>("f32_opt"),
                new Column<double>("f64"),
                new Column<double?>("f64_opt")
            }, null, globalProperties, leaveOpen: true))
            {
                using var group = writer.AppendRowGroup();
                group.NextColumn().LogicalWriter<float>(37).WriteBatch(floats);
                group.NextColumn().LogicalWriter<float?>(37).WriteBatch(nullableFloats);
                group.NextColumn().LogicalWriter<double>(37).WriteBatch(doubles);
                group.NextColumn().LogicalWriter<double?>(37).WriteBatch(nullableDoubles);
                writer.Close();
            }

            using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()));
            using var rowGroup = reader.RowGroup(0);
            for (var index = 0; index < 4; ++index)
            {
                using var metadata = rowGroup.MetaData.GetColumnChunkMetaData(index);
                Assert.Contains(Encoding.Alp, metadata.Encodings);
                Assert.DoesNotContain(Encoding.Unknown, metadata.Encodings);
            }

            Assert.Equal(floats, rowGroup.Column(0).LogicalReader<float>().ReadAll(floats.Length));
            Assert.Equal(nullableFloats, rowGroup.Column(1).LogicalReader<float?>().ReadAll(nullableFloats.Length));
            Assert.Equal(doubles, rowGroup.Column(2).LogicalReader<double>().ReadAll(doubles.Length));
            Assert.Equal(nullableDoubles, rowGroup.Column(3).LogicalReader<double?>().ReadAll(nullableDoubles.Length));
        }

        // 2. Per-column ALP encoding mixed with non-ALP columns
        using var doublePath = new ColumnPath("f64_alp");
        using (var perColumnProperties = new WriterPropertiesBuilder()
            .DisableDictionary()
            .Encoding("f32_alp", Encoding.Alp)
            .Encoding(doublePath, Encoding.Alp)
            .Encoding("f32_bss", Encoding.ByteStreamSplit)
            .Build())
        {
            Assert.Equal(Encoding.Alp, perColumnProperties.Encoding(new ColumnPath("f32_alp")));
            Assert.Equal(Encoding.Alp, perColumnProperties.Encoding(doublePath));
            Assert.Equal(Encoding.ByteStreamSplit, perColumnProperties.Encoding(new ColumnPath("f32_bss")));
            Assert.Equal(Encoding.Unknown, perColumnProperties.Encoding(new ColumnPath("f64_plain")));

            using var output = new MemoryStream();
            using (var writer = new ParquetFileWriter(output, new Column[]
            {
                new Column<float>("f32_alp"),
                new Column<double>("f64_alp"),
                new Column<float>("f32_bss"),
                new Column<double>("f64_plain")
            }, null, perColumnProperties, leaveOpen: true))
            {
                using var group = writer.AppendRowGroup();
                group.NextColumn().LogicalWriter<float>(31).WriteBatch(floats);
                group.NextColumn().LogicalWriter<double>(31).WriteBatch(doubles);
                group.NextColumn().LogicalWriter<float>(31).WriteBatch(floats);
                group.NextColumn().LogicalWriter<double>(31).WriteBatch(doubles);
                writer.Close();
            }

            using var reader = new ParquetFileReader(new MemoryStream(output.ToArray()));
            using var rowGroup = reader.RowGroup(0);
            using var meta0 = rowGroup.MetaData.GetColumnChunkMetaData(0);
            using var meta1 = rowGroup.MetaData.GetColumnChunkMetaData(1);
            using var meta2 = rowGroup.MetaData.GetColumnChunkMetaData(2);
            using var meta3 = rowGroup.MetaData.GetColumnChunkMetaData(3);

            Assert.Contains(Encoding.Alp, meta0.Encodings);
            Assert.Contains(Encoding.Alp, meta1.Encodings);
            Assert.Contains(Encoding.ByteStreamSplit, meta2.Encodings);
            Assert.DoesNotContain(Encoding.Alp, meta2.Encodings);
            Assert.Contains(Encoding.Plain, meta3.Encodings);
            Assert.DoesNotContain(Encoding.Alp, meta3.Encodings);

            Assert.Equal(floats, rowGroup.Column(0).LogicalReader<float>().ReadAll(floats.Length));
            Assert.Equal(doubles, rowGroup.Column(1).LogicalReader<double>().ReadAll(doubles.Length));
            Assert.Equal(floats, rowGroup.Column(2).LogicalReader<float>().ReadAll(floats.Length));
            Assert.Equal(doubles, rowGroup.Column(3).LogicalReader<double>().ReadAll(doubles.Length));
        }
    }

    [Fact]
    public void SelectedEncodingsWriteAndReadThroughNativeWriter()
    {
        var ints = Enumerable.Range(-512, 1024).ToArray();
        var floats = Enumerable.Range(0, 1024).Select(value => value * 0.25f).ToArray();
        var text = Enumerable.Range(0, 1024).Select(value => $"value-{value % 31:D2}").ToArray();
        using var builder = new WriterPropertiesBuilder().DisableDictionary()
            .Encoding("id", Encoding.DeltaBinaryPacked)
            .Encoding("score", Encoding.ByteStreamSplit)
            .Encoding("text", Encoding.DeltaLengthByteArray);
        using var properties = builder.Build();
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[] {
            new Column<int>("id"), new Column<float>("score"), new Column<string>("text")
        }, null, properties, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>(31).WriteBatch(ints);
            group.NextColumn().LogicalWriter<float>(31).WriteBatch(floats);
            group.NextColumn().LogicalWriter<string>(31).WriteBatch(text);
            writer.Close();
        }
        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(output.ToArray()));
        using var reader = new ParquetSharp.ParquetFileReader(input);
        using var rowGroup = reader.RowGroup(0);
        foreach (var index in Enumerable.Range(0, 3))
        {
            using var metadata = rowGroup.MetaData.GetColumnChunkMetaData(index);
            var expected = index switch
            {
                0 => ParquetSharp.Encoding.DeltaBinaryPacked,
                1 => ParquetSharp.Encoding.ByteStreamSplit,
                _ => ParquetSharp.Encoding.DeltaLengthByteArray
            };
            Assert.Contains(expected, metadata.Encodings);
        }
        using var intReader = rowGroup.Column(0).LogicalReader<int>();
        using var floatReader = rowGroup.Column(1).LogicalReader<float>();
        using var textReader = rowGroup.Column(2).LogicalReader<string>();
        Assert.Equal(ints, intReader.ReadAll(ints.Length));
        Assert.Equal(floats, floatReader.ReadAll(floats.Length));
        Assert.Equal(text, textReader.ReadAll(text.Length));
    }

    [Fact]
    public void AdvancedWriterPropertiesAreSnapshotsAndReachNativeMetadata()
    {
        var sorting = new WriterProperties.SortingColumn(1, isDescending: true, nullsFirst: false);
        using var builder = new WriterPropertiesBuilder()
            .DataPageVersion(ParquetDataPageVersion.V2)
            .SortingColumns(new[] { sorting })
            .EnableWritePageIndex();
        using var properties = builder.Build();
        Assert.Equal(ParquetDataPageVersion.V2, properties.DataPageVersion);
        Assert.True(properties.WritePageIndex);
        Assert.Equal(new[] { sorting }, properties.SortingColumns());
        var returned = properties.SortingColumns();
        returned[0] = new WriterProperties.SortingColumn(0, false, true);
        Assert.Equal(sorting, properties.SortingColumns()[0]);

        Assert.Throws<NotSupportedException>(() =>
            new WriterPropertiesBuilder().DataPageVersion(ParquetDataPageVersion.V1));
        Assert.Throws<InvalidOperationException>(() =>
            new WriterPropertiesBuilder().DisableStatistics().EnableWritePageIndex().Build());
        Assert.Throws<InvalidOperationException>(() =>
            new WriterPropertiesBuilder().DisableWritePageIndex().DisableStatistics().EnableWritePageIndex().Build());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new WriterProperties.SortingColumn(-1, false, false));

        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[] {
            new Column<int>("id"), new Column<string>("label")
        }, null, properties, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 2, 3 });
            group.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "a", "b", "c" });
            writer.Close();
        }
        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(output.ToArray()));
        using var reader = new ParquetSharp.ParquetFileReader(input);
        using var rowGroup = reader.RowGroup(0);
        var actualSorting = rowGroup.MetaData.SortingColumns();
        Assert.Single(actualSorting);
        Assert.Equal(1, actualSorting[0].ColumnIndex);
        Assert.True(actualSorting[0].IsDescending);
        Assert.False(actualSorting[0].NullsFirst);
    }

    [Fact]
    public void ByteArrayLogicalAnnotationsWriteAndReadBack()
    {
        using var output = new MemoryStream();
        using (var writer = new ParquetFileWriter(output, new Column[] {
            new Column<byte[]>("enum", LogicalType.Enum()),
            new Column<byte[]>("json", LogicalType.Json()),
            new Column<byte[]>("bson", LogicalType.Bson())
        }, leaveOpen: true))
        {
            using var group = writer.AppendRowGroup();
            group.NextColumn().LogicalWriter<byte[]>().WriteBatch(new[] { new byte[] { 1 } });
            group.NextColumn().LogicalWriter<byte[]>().WriteBatch(new[] { new byte[] { 2 } });
            group.NextColumn().LogicalWriter<byte[]>().WriteBatch(new[] { new byte[] { 3 } });
            writer.Close();
        }
        using var input = new ParquetSharp.IO.ManagedRandomAccessFile(new MemoryStream(output.ToArray()));
        using var reader = new ParquetSharp.ParquetFileReader(input);
        var expected = new[]
        {
            ParquetSharp.LogicalTypeEnum.Enum,
            ParquetSharp.LogicalTypeEnum.Json,
            ParquetSharp.LogicalTypeEnum.Bson
        };
        for (var index = 0; index < expected.Length; ++index)
        {
            using var logicalType = reader.FileMetaData.Schema.Column(index).LogicalType;
            Assert.Equal(expected[index], logicalType.Type);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void PerColumnSettingsReachMetadataAndReadback(int dictionaryMode)
    {
        using var literal = new ColumnPath(new[] { "literal.dot" });
        using var binaryPath = new ColumnPath(new[] { "binary" });
        using var idPath = new ColumnPath("id");
        using var builder = new WriterPropertiesBuilder().Compression(Compression.Snappy).DisableStatistics();
        if (dictionaryMode == 1) builder.EnableDictionary();
        if (dictionaryMode == 2) builder.DisableDictionary();
        builder.Compression(literal, Compression.Gzip).CompressionLevel("literal.dot", 9)
            .DisableDictionary(literal).EnableStatistics("literal.dot")
            .Compression("id", Compression.Zstd).CompressionLevel(idPath, 5).EnableDictionary("id")
            .Compression(binaryPath, Compression.Uncompressed).DisableDictionary("binary").EnableStatistics(binaryPath);
        using var properties = builder.Build();
        builder.Compression("id", Compression.Snappy).DisableDictionary("id").DisableStatistics(binaryPath);
        var path = Path.GetTempFileName();
        var ids = new[] { 1, 1, 2, 1 };
        var text = new string?[] { "same", null, "", "same" };
        var bytes = new byte[]?[] { new byte[] { 1 }, null, Array.Empty<byte>(), new byte[] { 1 } };
        try
        {
            using (var file = new ParquetFileWriter(path, new Column[] {
                new Column<int>("id"), new Column<string>("literal.dot"), new Column<byte[]>("binary"),
                new Column<string>("defaultText"), new Column<int>("defaultInt") }, properties))
            {
                for (var groupIndex = 0; groupIndex < 2; ++groupIndex)
                {
                    using var group = file.AppendRowGroup();
                    group.NextColumn().LogicalWriter<int>().WriteBatch(ids);
                    group.NextColumn().LogicalWriter<string?>().WriteBatch(text);
                    group.NextColumn().LogicalWriter<byte[]?>().WriteBatch(bytes);
                    group.NextColumn().LogicalWriter<string?>().WriteBatch(text);
                    group.NextColumn().LogicalWriter<int>().WriteBatch(ids);
                }
                file.Close();
            }
            using var reader = new ParquetSharp.ParquetFileReader(path);
            for (var groupIndex = 0; groupIndex < 2; ++groupIndex)
            {
                using var group = reader.RowGroup(groupIndex);
                var expectedCodecs = new[] { Compression.Zstd, Compression.Gzip, Compression.Uncompressed, Compression.Snappy, Compression.Snappy };
                var expectedDictionary = new[] { true, false, false, dictionaryMode != 2, dictionaryMode == 1 };
                for (var index = 0; index < expectedCodecs.Length; ++index)
                {
                    using var metadata = group.MetaData.GetColumnChunkMetaData(index);
                    Assert.Equal((ParquetSharp.Compression)expectedCodecs[index], metadata.Compression);
                    Assert.Equal(index == 1 || index == 2, metadata.IsStatsSet);
                    Assert.Equal(expectedDictionary[index], Array.Exists(metadata.Encodings, e => e == ParquetSharp.Encoding.RleDictionary));
                }
                using var idReader = group.Column(0).LogicalReader<int>();
                using var textReader = group.Column(1).LogicalReader<string?>();
                using var binaryReader = group.Column(2).LogicalReader<byte[]?>();
                using var defaultTextReader = group.Column(3).LogicalReader<string?>();
                using var defaultIntReader = group.Column(4).LogicalReader<int>();
                Assert.Equal(ids, idReader.ReadAll(4));
                Assert.Equal(text, textReader.ReadAll(4));
                var actualBytes = binaryReader.ReadAll(4);
                for (var index = 0; index < bytes.Length; ++index) Assert.Equal(bytes[index], actualBytes[index]);
                Assert.Equal(text, defaultTextReader.ReadAll(4));
                Assert.Equal(ids, defaultIntReader.ReadAll(4));
            }
        }
        finally { File.Delete(path); }
    }

    private static void AssertQueries(ParquetSharp.WriterProperties reference, ParquetSharp.Schema.ColumnPath referencePath,
        WriterProperties ours, ColumnPath path)
    {
        Assert.Equal((int)reference.Compression(referencePath), (int)ours.Compression(path));
        Assert.Equal(reference.CompressionLevel(referencePath), ours.CompressionLevel(path));
        Assert.Equal(reference.DictionaryEnabled(referencePath), ours.DictionaryEnabled(path));
        Assert.Equal(reference.StatisticsEnabled(referencePath), ours.StatisticsEnabled(path));
    }
}
