using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ParquetSharpRust.Schema;
using Xunit;

namespace ParquetSharpRust.Test;

[Collection("Managed memory pool")]
public sealed class TestParquetInspector
{
    [Fact]
    public void InspectValidatesNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => ParquetInspector.Inspect((string)null!));
        Assert.Throws<ArgumentNullException>(() => ParquetInspector.Inspect("file.parquet", (ReaderProperties)null!));
        Assert.Throws<ArgumentNullException>(() => ParquetInspector.Inspect((Stream)null!));
        Assert.Throws<ArgumentNullException>(() => ParquetInspector.Inspect(new MemoryStream(), (ReaderProperties)null!));
        Assert.Throws<ArgumentNullException>(() => ParquetInspector.Inspect((ParquetFileReader)null!));
        Assert.Throws<ArgumentNullException>(() => ParquetInspector.Inspect((FileMetaData)null!));
    }

    [Fact]
    public void DefaultOptionsHavePrivacySafeAndTokenEfficientDefaults()
    {
        var options = new ParquetInspectionOptions();
        Assert.False(options.IncludeColumnStatisticsValues);
        Assert.False(options.IncludeKeyValueMetadata);
        Assert.True(options.IncludePageIndexSummary);
    }

    [Fact]
    public void InspectRedactsFilePathKeyValueMetadataAndColumnStatisticsByDefault()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "psr_secret_path_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var filePath = Path.Combine(tempDir, "sensitive_customer_dump.parquet");

        try
        {
            var kvMeta = new Dictionary<string, string>
            {
                ["z_token"] = "SECRET_BEARER_TOKEN_XYZ",
                ["a_owner"] = "alice@example.internal"
            };

            using var props = new WriterPropertiesBuilder()
                .CreatedBy("inspector-privacy-test")
                .Compression(Compression.Zstd)
                .EnableStatistics()
                .Build();

            using (var writer = new ParquetFileWriter(
                filePath,
                new Column[]
                {
                    new Column<int>("user_id"),
                    new Column<string>("ssn_token")
                },
                logicalTypeFactory: null,
                props,
                kvMeta))
            {
                using var rg = writer.AppendRowGroup();
                rg.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 101, 202, 303 });
                rg.NextColumn().LogicalWriter<string>().WriteBatch(new[]
                {
                    "SSN_000_11_2222",
                    "SSN_555_66_7777",
                    "SSN_999_88_1111"
                });
                writer.Close();
            }

            var defaultReport = ParquetInspector.Inspect(filePath);
            var defaultJson = defaultReport.ToJson();

            Assert.Equal(ParquetInspector.CurrentSchemaVersion, defaultReport.SchemaVersion);
            Assert.Equal("inspector-privacy-test", defaultReport.CreatedBy);
            Assert.Equal(3, defaultReport.NumRows);
            Assert.Equal(1, defaultReport.NumRowGroups);
            Assert.Equal(2, defaultReport.NumColumns);
            Assert.Equal(2, defaultReport.KeyValueMetadataCount);
            Assert.True(defaultReport.KeyValueMetadataRedacted);
            Assert.Null(defaultReport.KeyValueMetadata);

            var ssnCol = defaultReport.Columns[1];
            Assert.Equal(1, ssnCol.ColumnIndex);
            Assert.Equal("ssn_token", ssnCol.ColumnPath);
            Assert.True(ssnCol.HasStatistics);
            Assert.True(ssnCol.StatisticsBytes > 0);
            Assert.True(ssnCol.StatisticsValuesRedacted);
            Assert.Null(ssnCol.Statistics);
            Assert.Null(ssnCol.MinValue);
            Assert.Null(ssnCol.MaxValue);
            Assert.Null(ssnCol.NullCount);
            Assert.Null(ssnCol.DistinctCount);

            // Verify sensitive values and file path are absent from serialized JSON.
            Assert.DoesNotContain("sensitive_customer_dump", defaultJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("psr_secret_path_", defaultJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SECRET_BEARER_TOKEN_XYZ", defaultJson, StringComparison.Ordinal);
            Assert.DoesNotContain("alice@example.internal", defaultJson, StringComparison.Ordinal);
            Assert.DoesNotContain("SSN_000_11_2222", defaultJson, StringComparison.Ordinal);
            Assert.DoesNotContain("SSN_999_88_1111", defaultJson, StringComparison.Ordinal);

            // Now inspect with opt-in flags enabled.
            var fullOptions = new ParquetInspectionOptions
            {
                IncludeKeyValueMetadata = true,
                IncludeColumnStatisticsValues = true,
                IncludePageIndexSummary = true
            };
            var fullReport = ParquetInspector.Inspect(filePath, fullOptions);
            var fullJson = fullReport.ToJson();

            Assert.False(fullReport.KeyValueMetadataRedacted);
            Assert.NotNull(fullReport.KeyValueMetadata);
            Assert.Equal(new[] { "a_owner", "z_token" }, fullReport.KeyValueMetadata!.Keys.ToArray());
            Assert.Equal("SECRET_BEARER_TOKEN_XYZ", fullReport.KeyValueMetadata["z_token"]);

            var fullSsnCol = fullReport.Columns[1];
            Assert.False(fullSsnCol.StatisticsValuesRedacted);
            Assert.NotNull(fullSsnCol.Statistics);
            Assert.Equal("SSN_000_11_2222", fullSsnCol.MinValue);
            Assert.Equal("SSN_999_88_1111", fullSsnCol.MaxValue);
            Assert.Equal(0, fullSsnCol.NullCount);
            Assert.Equal("SSN_000_11_2222", fullSsnCol.Statistics!.MinValue);
            Assert.Equal("SSN_999_88_1111", fullSsnCol.Statistics.MaxValue);

            Assert.Contains("SECRET_BEARER_TOKEN_XYZ", fullJson, StringComparison.Ordinal);
            Assert.Contains("SSN_000_11_2222", fullJson, StringComparison.Ordinal);
            Assert.Contains("SSN_999_88_1111", fullJson, StringComparison.Ordinal);
            // File path remains excluded even when metadata/statistics values are included.
            Assert.DoesNotContain("sensitive_customer_dump", fullJson, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ComputesDictionaryFallbackRatioAcrossColumnsAndRowGroups()
    {
        const int rowCount = 600;
        var lowCardinality = Enumerable.Range(0, rowCount)
            .Select(i => $"category_{i % 4}")
            .ToArray();
        var highCardinalityFallback = Enumerable.Range(0, rowCount)
            .Select(i => $"unique_payload_{i:D6}_{new string((char)('a' + (i % 26)), 48)}")
            .ToArray();
        var plainOnly = Enumerable.Range(0, rowCount)
            .Select(i => i * 7)
            .ToArray();

        using var props = new WriterPropertiesBuilder()
            .Compression(Compression.Uncompressed)
            .EnableDictionary("low_card")
            .EnableDictionary("high_card_fallback")
            .DisableDictionary("plain_only")
            .DictionaryPagesizeLimit(256)
            .DataPagesize(256)
            .WriteBatchSize(32)
            .Build();

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            stream,
            new Column[]
            {
                new Column<string>("low_card"),
                new Column<string>("high_card_fallback"),
                new Column<int>("plain_only")
            },
            logicalTypeFactory: null,
            props,
            leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.NextColumn().LogicalWriter<string>().WriteBatch(lowCardinality);
            rg.NextColumn().LogicalWriter<string>().WriteBatch(highCardinalityFallback);
            rg.NextColumn().LogicalWriter<int>().WriteBatch(plainOnly);
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        var report = ParquetInspector.Inspect(reader);

        var lowCardSummary = report.Columns[0];
        Assert.Equal("low_card", lowCardSummary.ColumnPath);
        Assert.True(lowCardSummary.DictionaryPageCount >= 1);
        Assert.True(lowCardSummary.DictionaryDataPageCount >= 1);
        Assert.Equal(0, lowCardSummary.PlainDataPageCount);
        Assert.Equal(0, lowCardSummary.FallbackPlainDataPageCount);
        Assert.Equal(0.0, lowCardSummary.DictionaryFallbackRatio);
        Assert.False(lowCardSummary.HasDictionaryFallback);

        var fallbackSummary = report.Columns[1];
        Assert.Equal("high_card_fallback", fallbackSummary.ColumnPath);
        Assert.True(fallbackSummary.DictionaryPageCount >= 1);
        Assert.True(fallbackSummary.DictionaryDataPageCount >= 1);
        Assert.True(fallbackSummary.PlainDataPageCount >= 1);
        Assert.Equal(fallbackSummary.PlainDataPageCount, fallbackSummary.FallbackPlainDataPageCount);
        var expectedRatio = (double)fallbackSummary.FallbackPlainDataPageCount
            / (fallbackSummary.DictionaryDataPageCount + fallbackSummary.FallbackPlainDataPageCount);
        Assert.Equal(expectedRatio, fallbackSummary.DictionaryFallbackRatio, precision: 10);
        Assert.True(fallbackSummary.DictionaryFallbackRatio > 0.0 && fallbackSummary.DictionaryFallbackRatio < 1.0);
        Assert.True(fallbackSummary.HasDictionaryFallback);
        Assert.Contains(Encoding.Plain, fallbackSummary.Encodings);

        var plainOnlySummary = report.Columns[2];
        Assert.Equal("plain_only", plainOnlySummary.ColumnPath);
        Assert.Equal(0, plainOnlySummary.DictionaryPageCount);
        Assert.Equal(0, plainOnlySummary.DictionaryDataPageCount);
        Assert.True(plainOnlySummary.PlainDataPageCount >= 1);
        Assert.Equal(0, plainOnlySummary.FallbackPlainDataPageCount);
        Assert.Equal(0.0, plainOnlySummary.DictionaryFallbackRatio);
        Assert.False(plainOnlySummary.HasDictionaryFallback);
    }

    [Fact]
    public void DetectsTrailingTinyRowGroupVersusConsistentlyUndersizedRowGroups()
    {
        // Case 1: Consistently under-sized row groups ([100, 100, 100] rows)
        using var uniformStream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            uniformStream,
            new Column[] { new Column<long>("id") },
            leaveOpen: true))
        {
            for (var rgIdx = 0; rgIdx < 3; ++rgIdx)
            {
                using var rg = writer.AppendRowGroup();
                rg.NextColumn().LogicalWriter<long>().WriteBatch(
                    Enumerable.Range(0, 100).Select(i => (long)i).ToArray());
            }
            writer.Close();
        }

        var uniformReport = ParquetInspector.Inspect(new MemoryStream(uniformStream.ToArray()));
        Assert.Equal(300, uniformReport.NumRows);
        Assert.Equal(3, uniformReport.NumRowGroups);
        Assert.Equal(100, uniformReport.MinRows);
        Assert.Equal(100.0, uniformReport.MedianRows);
        Assert.Equal(100, uniformReport.MaxRows);
        Assert.Equal(1.0, uniformReport.RowCountSkewRatio, precision: 6);
        Assert.Equal(3, uniformReport.TooSmallRowGroupCount);
        Assert.Equal(0, uniformReport.TooLargeRowGroupCount);
        Assert.False(uniformReport.HasTrailingTinyRowGroup);
        Assert.True(uniformReport.AreRowGroupsConsistentlyUndersized);
        Assert.All(uniformReport.RowGroups, rg =>
        {
            Assert.True(rg.IsTooSmall);
            Assert.False(rg.IsTooLarge);
            Assert.False(rg.IsTrailingTinyRowGroup);
        });

        // Case 2: Trailing tiny row group ([1000, 1000, 1000, 25] rows)
        using var skewedStream = new MemoryStream();
        var rowGroupCounts = new[] { 1000, 1000, 1000, 25 };
        using (var writer = new ParquetFileWriter(
            skewedStream,
            new Column[] { new Column<long>("id") },
            leaveOpen: true))
        {
            foreach (var count in rowGroupCounts)
            {
                using var rg = writer.AppendRowGroup();
                rg.NextColumn().LogicalWriter<long>().WriteBatch(
                    Enumerable.Range(0, count).Select(i => (long)i).ToArray());
            }
            writer.Close();
        }

        var skewedReport = ParquetInspector.Inspect(new MemoryStream(skewedStream.ToArray()));
        Assert.Equal(3025, skewedReport.NumRows);
        Assert.Equal(4, skewedReport.NumRowGroups);
        Assert.Equal(25, skewedReport.MinRows);
        Assert.Equal(1000.0, skewedReport.MedianRows);
        Assert.Equal(1000, skewedReport.MaxRows);
        Assert.Equal(40.0, skewedReport.RowCountSkewRatio, precision: 6);
        Assert.True(skewedReport.ByteSizeSkewRatio > 1.0);
        Assert.True(skewedReport.HasTrailingTinyRowGroup);
        Assert.False(skewedReport.AreRowGroupsConsistentlyUndersized);
        Assert.False(skewedReport.RowGroups[0].IsTrailingTinyRowGroup);
        Assert.False(skewedReport.RowGroups[1].IsTrailingTinyRowGroup);
        Assert.False(skewedReport.RowGroups[2].IsTrailingTinyRowGroup);
        Assert.True(skewedReport.RowGroups[3].IsTrailingTinyRowGroup);
    }

    [Fact]
    public void HealthyRowGroupOver16MbIsNotFlaggedTooSmallAndOver512MbIsFlaggedTooLarge()
    {
        // 2,200 rows * 8,192 bytes per row > 18 MB uncompressed (> 16 MB threshold).
        const int count = 2_200;
        var payload = new byte[8192];
        Array.Fill(payload, (byte)0x42);
        var values = new byte[count][];
        for (var i = 0; i < count; ++i)
        {
            values[i] = payload;
        }

        using var props = new WriterPropertiesBuilder()
            .Compression(Compression.Snappy)
            .DisableDictionary()
            .Build();

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            stream,
            new Column[] { new Column<byte[]>("big_col") },
            logicalTypeFactory: null,
            props,
            leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.NextColumn().LogicalWriter<byte[]>().WriteBatch(values);
            writer.Close();

            using var snapshot = writer.FileMetaData!;
            var report = snapshot.Inspect();
            Assert.Single(report.RowGroups);
            Assert.True(report.RowGroups[0].TotalUncompressedBytes >= ParquetInspector.MinRecommendedRowGroupUncompressedBytes);
            Assert.False(report.RowGroups[0].IsTooSmall);
            Assert.False(report.RowGroups[0].IsTooLarge);
            Assert.Equal(0, report.TooSmallRowGroupCount);
            Assert.Equal(0, report.TooLargeRowGroupCount);
            Assert.False(report.AreRowGroupsConsistentlyUndersized);
            Assert.True(report.OverallCompressionRatio > 1.0);

            // Verify > 512 MB row group is flagged as IsTooLarge by mutating totalByteSize in the metadata snapshot JSON.
            var rootField = typeof(FileMetaData).GetField(
                "_root",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var rawJson = ((JsonElement)rootField.GetValue(snapshot)!).GetRawText();
            var over512Mb = ParquetInspector.MaxRecommendedRowGroupUncompressedBytes + 1024;
            var actualUncompressed = report.RowGroups[0].TotalUncompressedBytes;
            var largeJson = rawJson.Replace(
                $"\"totalByteSize\":{actualUncompressed}",
                $"\"totalByteSize\":{over512Mb}",
                StringComparison.Ordinal);

            using var doc = JsonDocument.Parse(largeJson);
            var ctor = typeof(FileMetaData).GetConstructor(
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                null,
                new[] { typeof(JsonElement), typeof(long) },
                null)!;
            using var largeMeta = (FileMetaData)ctor.Invoke(new object[] { doc.RootElement, 512L });
            var largeReport = ParquetInspector.Inspect(largeMeta);

            Assert.Single(largeReport.RowGroups);
            Assert.False(largeReport.RowGroups[0].IsTooSmall);
            Assert.True(largeReport.RowGroups[0].IsTooLarge);
            Assert.Equal(0, largeReport.TooSmallRowGroupCount);
            Assert.Equal(1, largeReport.TooLargeRowGroupCount);
        }
    }

    [Fact]
    public void InspectsEncryptedFilesAndNestedRepeatedSizeStatistics()
    {
        var key = Enumerable.Range(1, 16).Select(b => (byte)b).ToArray();
        using var encryption = new FileEncryptionPropertiesBuilder(key).Build();
        using var props = new WriterPropertiesBuilder()
            .Encryption(encryption)
            .SetSizeStatisticsLevel(SizeStatisticsLevel.PageAndColumnChunk)
            .EnableWritePageIndex()
            .Build();

        using var schema = new GroupNode("schema", Repetition.Required, new Node[]
        {
            new GroupNode("tags", Repetition.Optional, new Node[]
            {
                new GroupNode("list", Repetition.Repeated, new Node[]
                {
                    new PrimitiveNode("element", Repetition.Optional, LogicalType.Int(32, isSigned: true), PhysicalType.Int32)
                })
            }, LogicalType.List())
        });

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            stream,
            schema,
            props,
            leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.NextColumn().LogicalWriter<int?[]>().WriteBatch(new[]
            {
                new int?[] { 1, 2, null, 3 },
                Array.Empty<int?>(),
                new int?[] { 10, 20 }
            });
            writer.Close();
        }

        using var decryption = new FileDecryptionPropertiesBuilder().FooterKey(key).Build();
        using var readerProps = ReaderProperties.GetDefaultReaderProperties();
        readerProps.FileDecryptionProperties = decryption;

        var report = ParquetInspector.Inspect(
            new MemoryStream(stream.ToArray()),
            readerProps,
            new ParquetInspectionOptions { IncludeColumnStatisticsValues = true });

        Assert.Equal(3, report.NumRows);
        Assert.Single(report.Columns);
        var col = report.Columns[0];
        Assert.Equal("tags.list.element", col.ColumnPath);
        Assert.True(col.HasSizeStatistics);
        Assert.True(col.RepetitionLevelHistogramBytes > 0);
        Assert.True(col.DefinitionLevelHistogramBytes > 0);
        Assert.True(col.SizeStatisticsBytes >= col.RepetitionLevelHistogramBytes + col.DefinitionLevelHistogramBytes);
        Assert.Equal("1", col.MinValue);
        Assert.Equal("20", col.MaxValue);
    }

    [Fact]
    public void ReportsCompressionRatioFileShareAndMetadataIndexAndBloomFilterOverhead()
    {
        using var props = new WriterPropertiesBuilder()
            .Compression(Compression.Zstd)
            .EnableStatistics()
            .EnableWritePageIndex()
            .SetSizeStatisticsLevel(SizeStatisticsLevel.PageAndColumnChunk)
            .EnableBloomFilter("filtered_str")
            .BloomFilterNdv("filtered_str", 64UL)
            .DisableBloomFilter("unfiltered_num")
            .DataPagesize(128)
            .WriteBatchSize(16)
            .Build();

        const int rows = 128;
        var strings = Enumerable.Range(0, rows)
            .Select(i => i % 5 == 0 ? null : $"item_{i:D4}_repeated_segment_for_compression")
            .ToArray();
        var numbers = Enumerable.Range(0, rows)
            .Select(i => (long?)(i * 100L))
            .ToArray();
        numbers[3] = null;

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            stream,
            new Column[]
            {
                new Column<string?>("filtered_str"),
                new Column<long?>("unfiltered_num")
            },
            logicalTypeFactory: null,
            props,
            leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.NextColumn().LogicalWriter<string?>().WriteBatch(strings);
            rg.NextColumn().LogicalWriter<long?>().WriteBatch(numbers);
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        var report = ParquetInspector.Inspect(
            reader,
            new ParquetInspectionOptions
            {
                IncludeColumnStatisticsValues = true,
                IncludePageIndexSummary = true
            });

        Assert.Equal(rows, report.NumRows);
        Assert.Equal(1, report.NumRowGroups);
        Assert.Equal(2, report.NumColumns);
        Assert.True(report.TotalCompressedBytes > 0);
        Assert.True(report.TotalUncompressedBytes > 0);
        Assert.Equal(
            (double)report.TotalUncompressedBytes / report.TotalCompressedBytes,
            report.OverallCompressionRatio,
            precision: 10);

        var col0 = report.Columns[0];
        var col1 = report.Columns[1];

        Assert.Equal(0, col0.ColumnIndex);
        Assert.Equal("filtered_str", col0.ColumnPath);
        Assert.Equal(PhysicalType.ByteArray, col0.PhysicalType);
        Assert.Equal("String", col0.LogicalType);
        Assert.Equal(Compression.Zstd, col0.Compression);
        Assert.Equal(rows, col0.TotalValues);
        Assert.True(col0.AverageBytesPerValue > 0.0);
        Assert.Equal((double)col0.TotalCompressedBytes / rows, col0.AverageBytesPerValue, precision: 10);
        Assert.Equal(
            (double)col0.TotalUncompressedBytes / col0.TotalCompressedBytes,
            col0.CompressionRatio,
            precision: 10);

        // File size shares across all columns sum to 100%.
        Assert.Equal(100.0, col0.FileSizeSharePercent + col1.FileSizeSharePercent, precision: 8);

        // Statistics & SizeStatistics
        Assert.True(col0.HasStatistics);
        Assert.True(col0.StatisticsBytes > 0);
        Assert.Equal(strings.Count(s => s == null), col0.NullCount);
        Assert.True(col0.HasSizeStatistics);
        Assert.True(col0.SizeStatisticsBytes > 0);
        Assert.True(col0.UnencodedByteArrayDataBytes > 0);
        Assert.True(col0.DefinitionLevelHistogramBytes > 0);

        Assert.True(col1.HasStatistics);
        Assert.Equal("0", col1.MinValue);
        Assert.Equal(((rows - 1) * 100L).ToString(), col1.MaxValue);
        Assert.Equal(1, col1.NullCount);
        Assert.True(col1.HasSizeStatistics);
        Assert.Null(col1.UnencodedByteArrayDataBytes);
        Assert.True(col1.DefinitionLevelHistogramBytes > 0);

        // ColumnIndex & OffsetIndex
        Assert.True(col0.HasColumnIndex);
        Assert.True(col0.ColumnIndexBytes > 0);
        Assert.True(col0.HasOffsetIndex);
        Assert.True(col0.OffsetIndexBytes > 0);
        Assert.NotNull(col0.PageIndexSummary);
        Assert.Equal(col0.ColumnIndexBytes + col0.OffsetIndexBytes, col0.PageIndexSummary!.TotalPageIndexBytes);
        Assert.True(col0.PageIndexSummary.IndexedPageCount >= 1);

        Assert.True(col1.HasColumnIndex);
        Assert.True(col1.HasOffsetIndex);
        Assert.NotNull(col1.PageIndexSummary);
        Assert.Equal(BoundaryOrder.Ascending, col1.PageIndexSummary!.BoundaryOrder);

        // BloomFilter presence & byte length
        Assert.True(col0.HasBloomFilter);
        Assert.True(col0.BloomFilterBytes > 0);
        Assert.False(col1.HasBloomFilter);
        Assert.Equal(0, col1.BloomFilterBytes);

        // Disabling IncludePageIndexSummary omits PageIndexSummary
        var noPageIndexReport = ParquetInspector.Inspect(
            reader,
            new ParquetInspectionOptions { IncludePageIndexSummary = false });
        Assert.Null(noPageIndexReport.Columns[0].PageIndexSummary);
        Assert.False(noPageIndexReport.Columns[0].HasColumnIndex);
        Assert.Equal(0, noPageIndexReport.Columns[0].ColumnIndexBytes);
    }

    [Fact]
    public void AggregatesColumnStatisticsAcrossMultipleRowGroupsAndSupportsEmptyFiles()
    {
        // Multi-row-group statistics aggregation
        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            stream,
            new Column[]
            {
                new Column<int?>("int_col"),
                new Column<double>("dbl_col"),
                new Column<string>("str_col")
            },
            leaveOpen: true))
        {
            using (var rg0 = writer.AppendRowGroup())
            {
                rg0.NextColumn().LogicalWriter<int?>().WriteBatch(new int?[] { 10, null, 50 });
                rg0.NextColumn().LogicalWriter<double>().WriteBatch(new[] { 1.5, 2.5, 3.5 });
                rg0.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "charlie", "delta", "echo" });
            }
            using (var rg1 = writer.AppendRowGroup())
            {
                rg1.NextColumn().LogicalWriter<int?>().WriteBatch(new int?[] { -25, null, null, 120 });
                rg1.NextColumn().LogicalWriter<double>().WriteBatch(new[] { -9.25, double.NaN, 42.0, 0.0 });
                rg1.NextColumn().LogicalWriter<string>().WriteBatch(new[] { "alpha", "bravo", "foxtrot", "zulu" });
            }
            writer.Close();
        }

        var report = ParquetInspector.Inspect(
            new MemoryStream(stream.ToArray()),
            new ParquetInspectionOptions { IncludeColumnStatisticsValues = true });

        Assert.Equal(7, report.NumRows);
        Assert.Equal(2, report.NumRowGroups);
        Assert.Equal(3, report.MinRows);
        Assert.Equal(3.5, report.MedianRows);
        Assert.Equal(4, report.MaxRows);

        var intCol = report.Columns[0];
        Assert.Equal("-25", intCol.MinValue);
        Assert.Equal("120", intCol.MaxValue);
        Assert.Equal(3, intCol.NullCount);

        var dblCol = report.Columns[1];
        Assert.Equal("-9.25", dblCol.MinValue);
        Assert.Equal("1", dblCol.NanCount?.ToString());

        var strCol = report.Columns[2];
        Assert.Equal("alpha", strCol.MinValue);
        Assert.Equal("zulu", strCol.MaxValue);
        Assert.Equal(0, strCol.NullCount);

        // Empty file with 0 row groups
        using var emptyStream = new MemoryStream();
        using (var emptyWriter = new ParquetFileWriter(
            emptyStream,
            new Column[] { new Column<int>("id") },
            leaveOpen: true))
        {
            emptyWriter.Close();
        }

        var emptyReport = ParquetInspector.Inspect(new MemoryStream(emptyStream.ToArray()));
        Assert.Equal(0, emptyReport.NumRows);
        Assert.Equal(0, emptyReport.NumRowGroups);
        Assert.Equal(1, emptyReport.NumColumns);
        Assert.Equal(0, emptyReport.TotalCompressedBytes);
        Assert.Equal(0, emptyReport.TotalUncompressedBytes);
        Assert.Equal(0.0, emptyReport.OverallCompressionRatio);
        Assert.Empty(emptyReport.RowGroups);
        Assert.Single(emptyReport.Columns);
        Assert.Equal(0, emptyReport.Columns[0].TotalValues);
        Assert.Equal(0.0, emptyReport.Columns[0].AverageBytesPerValue);
    }

    [Fact]
    public void ToJsonIsDeterministicSchemaVersionedAndConsistentAcrossAllEntrypoints()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            using var idNode = new PrimitiveNode("id", Repetition.Required, LogicalType.Int(32, isSigned: true), PhysicalType.Int32);
            using var tagNode = new PrimitiveNode("tag", Repetition.Optional, LogicalType.String(), PhysicalType.ByteArray);
            using var nestedGroup = new GroupNode("payload", Repetition.Required, new Node[] { idNode, tagNode });
            using var rootSchema = new GroupNode("events_schema", Repetition.Required, new Node[] { nestedGroup });

            using var props = new WriterPropertiesBuilder()
                .CreatedBy("deterministic-test")
                .Compression(Compression.Snappy)
                .Build();

            FileMetaData? writerMetaData;
            using (var writer = new ParquetFileWriter(tempFile, rootSchema, props))
            {
                using var rg = writer.AppendRowGroup();
                rg.NextColumn().LogicalWriter<int>().WriteBatch(new[] { 1, 2, 3, 4 });
                rg.NextColumn().LogicalWriter<string?>().WriteBatch(new[] { "a", null, "b", "c" });
                writer.Close();
                writerMetaData = writer.FileMetaData;
            }

            Assert.NotNull(writerMetaData);
            using var reader = new ParquetFileReader(tempFile);
            using var readerMetaData = reader.FileMetaData;

            var fromPath = ParquetInspector.Inspect(tempFile);
            var fromReader = ParquetInspector.Inspect(reader);
            var fromReaderMeta = ParquetInspector.Inspect(readerMetaData);
            var fromMethod = readerMetaData.Inspect();

            var jsonFromPath = fromPath.ToJson(indented: true);
            var jsonFromReader = fromReader.ToJson(indented: true);
            var jsonFromReaderMeta = fromReaderMeta.ToJson(indented: true);
            var jsonFromMethod = fromMethod.ToJson(indented: true);
            var compactJson = fromPath.ToJson(indented: false);

            Assert.Equal(jsonFromPath, jsonFromReader);
            Assert.Equal(jsonFromPath, jsonFromReaderMeta);
            Assert.Equal(jsonFromPath, jsonFromMethod);
            Assert.Contains("\n", jsonFromPath, StringComparison.Ordinal);
            Assert.DoesNotContain("\n", compactJson, StringComparison.Ordinal);

            using var doc = JsonDocument.Parse(jsonFromPath);
            var root = doc.RootElement;
            Assert.Equal("1.0", root.GetProperty("schemaVersion").GetString());
            Assert.Equal("PARQUET_2_6", root.GetProperty("parquetVersion").GetString());
            Assert.Equal("deterministic-test", root.GetProperty("createdBy").GetString());
            Assert.Equal("events_schema", root.GetProperty("schemaName").GetString());
            Assert.Equal(4, root.GetProperty("numRows").GetInt64());
            Assert.Equal(1, root.GetProperty("numRowGroups").GetInt32());
            Assert.Equal(2, root.GetProperty("numColumns").GetInt32());

            var cols = root.GetProperty("columns");
            Assert.Equal("payload.id", cols[0].GetProperty("columnPath").GetString());
            Assert.Equal("payload.tag", cols[1].GetProperty("columnPath").GetString());
            Assert.Equal("Snappy", cols[0].GetProperty("compression").GetString());
        }
        finally
        {
            File.Delete(tempFile);
        }
    }
}
