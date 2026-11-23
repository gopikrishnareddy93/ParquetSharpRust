using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Apache.Arrow;
using Apache.Arrow.Types;
using ParquetSharpRust.Schema;
using Xunit;
using ArrowSchema = Apache.Arrow.Schema;

namespace ParquetSharpRust.Test;

[Collection("Managed memory pool")]
public sealed class TestParquetTuningAdvisor
{
    [Fact]
    public void AnalyzeValidatesNullAndInvalidArguments()
    {
        Assert.Throws<ArgumentNullException>(() => ParquetTuningAdvisor.Analyze((string)null!));
        Assert.Throws<ArgumentNullException>(() => ParquetTuningAdvisor.Analyze("file.parquet", (ReaderProperties)null!));
        Assert.Throws<ArgumentNullException>(() => ParquetTuningAdvisor.Analyze((Stream)null!));
        Assert.Throws<ArgumentNullException>(() => ParquetTuningAdvisor.Analyze((ParquetFileReader)null!));
        Assert.Throws<ArgumentNullException>(() => ParquetTuningAdvisor.Analyze((FileMetaData)null!));
        Assert.Throws<ArgumentNullException>(() => ParquetTuningAdvisor.Analyze((ParquetFileInspectionReport)null!));
        Assert.Throws<ArgumentNullException>(() => ParquetTuningAdvisor.AnalyzeSample(null!));

        var emptyReport = new ParquetFileInspectionReport();
        Assert.Throws<ArgumentOutOfRangeException>(() => ParquetTuningAdvisor.Analyze(emptyReport, (TuningGoal)999));

        var tuningReport = ParquetTuningAdvisor.Analyze(emptyReport);
        Assert.Throws<ArgumentNullException>(() => tuningReport.ApplyTo((WriterPropertiesBuilder)null!));
        Assert.Throws<ArgumentNullException>(() => tuningReport.ApplyTo((ReaderProperties)null!));
        Assert.Throws<ArgumentException>(() => tuningReport.ToCSharpBuilderCode(" "));
    }

    [Fact]
    public void Rule001_UnproductiveDictionaryFallback_RecommendsDisableDictionaryOrHigherLimit()
    {
        const int rowCount = 600;
        var lowCardinality = Enumerable.Range(0, rowCount)
            .Select(i => $"cat_{i % 4}")
            .ToArray();
        var highCardinality = Enumerable.Range(0, rowCount)
            .Select(i => $"unique_payload_{i:D6}_{new string((char)('a' + (i % 26)), 48)}")
            .ToArray();

        using var props = new WriterPropertiesBuilder()
            .Compression(Compression.Snappy)
            .EnableDictionary("low_card")
            .EnableDictionary("high_card")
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
                new Column<string>("high_card")
            },
            logicalTypeFactory: null,
            props,
            leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.NextColumn().LogicalWriter<string>().WriteBatch(lowCardinality);
            rg.NextColumn().LogicalWriter<string>().WriteBatch(highCardinality);
            writer.Close();
        }

        using var reader = new ParquetFileReader(new MemoryStream(stream.ToArray()));
        var report = ParquetTuningAdvisor.Analyze(reader, TuningGoal.MaxWriteThroughput);

        var rec001 = Assert.Single(
            report.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleUnproductiveDictionary && r.TargetColumn == "high_card");
        Assert.DoesNotContain(
            report.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleUnproductiveDictionary && r.TargetColumn == "low_card");

        Assert.Equal(TuningSeverity.High, rec001.Severity);
        Assert.Equal(TuningImpact.High, rec001.Impact);
        Assert.Equal(TuningGoal.MaxWriteThroughput, rec001.Goal);
        Assert.Contains("builder.DisableDictionary(\"high_card\");", rec001.SuggestedBuilderCalls);
        Assert.True((double)rec001.ObservedEvidence["dictionaryFallbackRatio"]! >= ParquetTuningAdvisor.HighDictionaryFallbackThreshold);

        using var tunedBuilder = new WriterPropertiesBuilder().EnableDictionary();
        report.ApplyTo(tunedBuilder);
        using var tunedProps = tunedBuilder.Build();
        Assert.False(tunedProps.DictionaryEnabled(new ColumnPath("high_card")));
        Assert.True(tunedProps.DictionaryEnabled(new ColumnPath("low_card")));

        // Verify moderate fallback under MinFileSize recommends increasing DictionaryPagesizeLimit
        var syntheticInspection = new ParquetFileInspectionReport
        {
            NumRows = 1000,
            NumRowGroups = 1,
            NumColumns = 1,
            Columns = new[]
            {
                new ColumnInspectionSummary
                {
                    ColumnIndex = 0,
                    ColumnName = "bounded_card",
                    ColumnPath = "bounded_card",
                    PhysicalType = PhysicalType.ByteArray,
                    LogicalType = "String",
                    Compression = Compression.Zstd,
                    TotalValues = 1000,
                    TotalUncompressedBytes = 16384,
                    TotalCompressedBytes = 8192,
                    DictionaryPageCount = 1,
                    DictionaryDataPageCount = 7,
                    PlainDataPageCount = 3,
                    FallbackPlainDataPageCount = 3,
                    DictionaryFallbackRatio = 0.30,
                    HasDictionaryFallback = true,
                    Encodings = new[] { Encoding.RleDictionary, Encoding.Plain }
                }
            }
        };

        var minSizeReport = ParquetTuningAdvisor.Analyze(syntheticInspection, TuningGoal.MinFileSize);
        var minSizeRec = Assert.Single(
            minSizeReport.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleUnproductiveDictionary);
        Assert.Equal(TuningSeverity.Medium, minSizeRec.Severity);
        Assert.Contains("builder.DictionaryPagesizeLimit(2097152);", minSizeRec.SuggestedBuilderCalls);

        using var minSizeBuilder = new WriterPropertiesBuilder();
        minSizeReport.ApplyTo(minSizeBuilder);
        using var minSizeProps = minSizeBuilder.Build();
        Assert.Equal(2L * 1024 * 1024, minSizeProps.DictionaryPagesizeLimit);
    }

    [Fact]
    public void Rule002_FloatingPointPlainEncoding_RecommendsAlpOrByteStreamSplit()
    {
        const int count = 512;
        var doubles = Enumerable.Range(0, count).Select(i => 100.0 + i * 0.125).ToArray();
        var floats = Enumerable.Range(0, count).Select(i => (float)(10.0 + i * 0.25)).ToArray();

        using var props = new WriterPropertiesBuilder()
            .Compression(Compression.Snappy)
            .DisableDictionary()
            .Build();

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            stream,
            new Column[]
            {
                new Column<double>("sensor_double"),
                new Column<float>("sensor_float")
            },
            logicalTypeFactory: null,
            props,
            leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.NextColumn().LogicalWriter<double>().WriteBatch(doubles);
            rg.NextColumn().LogicalWriter<float>().WriteBatch(floats);
            writer.Close();
        }

        // Balanced / MinFileSize -> recommends Encoding.Alp
        var balancedReport = ParquetTuningAdvisor.Analyze(new MemoryStream(stream.ToArray()), TuningGoal.Balanced);
        var doubleRec = Assert.Single(
            balancedReport.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleFloatingPointEncoding && r.TargetColumn == "sensor_double");
        var floatRec = Assert.Single(
            balancedReport.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleFloatingPointEncoding && r.TargetColumn == "sensor_float");

        Assert.Contains("builder.DisableDictionary(\"sensor_double\");", doubleRec.SuggestedBuilderCalls);
        Assert.Contains("builder.Encoding(\"sensor_double\", Encoding.Alp);", doubleRec.SuggestedBuilderCalls);
        Assert.Equal("Alp", doubleRec.ObservedEvidence["recommendedEncoding"]);

        // MaxWriteThroughput -> recommends Encoding.ByteStreamSplit
        var throughputReport = ParquetTuningAdvisor.Analyze(new MemoryStream(stream.ToArray()), TuningGoal.MaxWriteThroughput);
        var throughputDoubleRec = Assert.Single(
            throughputReport.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleFloatingPointEncoding && r.TargetColumn == "sensor_double");
        Assert.Contains("builder.Encoding(\"sensor_double\", Encoding.ByteStreamSplit);", throughputDoubleRec.SuggestedBuilderCalls);
        Assert.Equal("ByteStreamSplit", throughputDoubleRec.ObservedEvidence["recommendedEncoding"]);

        // Applying the balanced report and re-writing eliminates PSR_TUNE_002
        using var tunedBuilder = new WriterPropertiesBuilder().Compression(Compression.Zstd);
        balancedReport.ApplyTo(tunedBuilder);
        using var tunedProps = tunedBuilder.Build();

        using var tunedStream = new MemoryStream();
        using (var tunedWriter = new ParquetFileWriter(
            tunedStream,
            new Column[]
            {
                new Column<double>("sensor_double"),
                new Column<float>("sensor_float")
            },
            logicalTypeFactory: null,
            tunedProps,
            leaveOpen: true))
        {
            using var rg = tunedWriter.AppendRowGroup();
            rg.NextColumn().LogicalWriter<double>().WriteBatch(doubles);
            rg.NextColumn().LogicalWriter<float>().WriteBatch(floats);
            tunedWriter.Close();
        }

        var reanalyzed = ParquetTuningAdvisor.Analyze(new MemoryStream(tunedStream.ToArray()), TuningGoal.Balanced);
        Assert.DoesNotContain(reanalyzed.Recommendations, r => r.Code == ParquetTuningAdvisor.RuleFloatingPointEncoding);
    }

    [Fact]
    public void Rule003_MonotonicIntegerAndTimestampColumn_RecommendsDeltaBinaryPacked()
    {
        const int count = 500;
        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var timestamps = Enumerable.Range(0, count).Select(i => baseTime.AddMilliseconds(i * 10)).ToArray();
        var eventIds = Enumerable.Range(0, count).Select(i => 1_000_000L + i).ToArray();

        using var props = new WriterPropertiesBuilder()
            .Compression(Compression.Snappy)
            .DisableDictionary()
            .Build();

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            stream,
            new Column[]
            {
                new Column<DateTime>("event_timestamp", LogicalType.Timestamp(true, TimeUnit.Millis)),
                new Column<long>("event_id")
            },
            logicalTypeFactory: null,
            props,
            leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.NextColumn().LogicalWriter<DateTime>().WriteBatch(timestamps);
            rg.NextColumn().LogicalWriter<long>().WriteBatch(eventIds);
            writer.Close();
        }

        var report = ParquetTuningAdvisor.Analyze(new MemoryStream(stream.ToArray()), TuningGoal.Balanced);

        var tsRec = Assert.Single(
            report.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleMonotonicOrTemporalDeltaEncoding && r.TargetColumn == "event_timestamp");
        var idRec = Assert.Single(
            report.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleMonotonicOrTemporalDeltaEncoding && r.TargetColumn == "event_id");

        Assert.Equal(TuningSeverity.High, tsRec.Severity);
        Assert.Equal( true, tsRec.ObservedEvidence["isTemporalLogicalType"]);
        Assert.Contains("builder.DisableDictionary(\"event_timestamp\");", tsRec.SuggestedBuilderCalls);
        Assert.Contains("builder.Encoding(\"event_timestamp\", Encoding.DeltaBinaryPacked);", tsRec.SuggestedBuilderCalls);

        Assert.Equal(true, idRec.ObservedEvidence["isIdentifierOrSequenceName"]);
        Assert.Contains("builder.Encoding(\"event_id\", Encoding.DeltaBinaryPacked);", idRec.SuggestedBuilderCalls);

        // Apply recommendations and verify DeltaBinaryPacked is configured and suppresses PSR_TUNE_003 on re-inspection
        using var tunedBuilder = new WriterPropertiesBuilder().Compression(Compression.Zstd);
        report.ApplyTo(tunedBuilder);
        using var tunedProps = tunedBuilder.Build();

        using var tunedStream = new MemoryStream();
        using (var tunedWriter = new ParquetFileWriter(
            tunedStream,
            new Column[]
            {
                new Column<DateTime>("event_timestamp", LogicalType.Timestamp(true, TimeUnit.Millis)),
                new Column<long>("event_id")
            },
            logicalTypeFactory: null,
            tunedProps,
            leaveOpen: true))
        {
            using var rg = tunedWriter.AppendRowGroup();
            rg.NextColumn().LogicalWriter<DateTime>().WriteBatch(timestamps);
            rg.NextColumn().LogicalWriter<long>().WriteBatch(eventIds);
            tunedWriter.Close();
        }

        var reanalyzed = ParquetTuningAdvisor.Analyze(new MemoryStream(tunedStream.ToArray()), TuningGoal.Balanced);
        Assert.DoesNotContain(reanalyzed.Recommendations, r => r.Code == ParquetTuningAdvisor.RuleMonotonicOrTemporalDeltaEncoding);
    }

    [Fact]
    public void Rule004_DecimalFixedLenByteArrayWithPrecisionAtMost18_RecommendsStoreDecimalAsInteger()
    {
        var smallDecimals = new[] { 12.34m, 56.78m, 90.12m, -45.67m };
        var wideDecimals = new[] { 12345678901234567890.1234m, 98765432109876543210.5678m, 1.0001m, 2.0002m };

        using var props = new WriterPropertiesBuilder()
            .Compression(Compression.Zstd)
            .DisableStoreDecimalAsInteger()
            .Build();

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            stream,
            new Column[]
            {
                new Column<decimal>("price_dec10", LogicalType.Decimal(10, 2)),
                new Column<decimal>("amount_dec24", LogicalType.Decimal(24, 4))
            },
            logicalTypeFactory: null,
            props,
            leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.NextColumn().LogicalWriter<decimal>().WriteBatch(smallDecimals);
            rg.NextColumn().LogicalWriter<decimal>().WriteBatch(wideDecimals);
            writer.Close();
        }

        var report = ParquetTuningAdvisor.Analyze(new MemoryStream(stream.ToArray()), TuningGoal.Balanced);

        var decRec = Assert.Single(
            report.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleDecimalStorageWidth && r.TargetColumn == "price_dec10");
        Assert.DoesNotContain(
            report.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleDecimalStorageWidth && r.TargetColumn == "amount_dec24");

        Assert.Equal(TuningSeverity.High, decRec.Severity);
        Assert.Equal(10, decRec.ObservedEvidence["decimalPrecision"]);
        Assert.Equal(2, decRec.ObservedEvidence["decimalScale"]);
        Assert.Equal("FixedLenByteArray", decRec.ObservedEvidence["currentPhysicalType"]);
        Assert.Equal("Int64", decRec.ObservedEvidence["recommendedPhysicalType"]);
        Assert.Contains("builder.EnableStoreDecimalAsInteger();", decRec.SuggestedBuilderCalls);

        using var tunedBuilder = new WriterPropertiesBuilder();
        report.ApplyTo(tunedBuilder);
        using var tunedProps = tunedBuilder.Build();
        Assert.True(tunedProps.StoreDecimalAsInteger);
    }

    [Fact]
    public void Rule005_SuboptimalRowGroupSizing_RecommendsMaxRowGroupLengthAndWriteBatchSize()
    {
        // Write 3 small row groups (< 16 MB each)
        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            stream,
            new Column[] { new Column<long>("val") },
            leaveOpen: true))
        {
            for (var rgIdx = 0; rgIdx < 3; ++rgIdx)
            {
                using var rg = writer.AppendRowGroup();
                rg.NextColumn().LogicalWriter<long>().WriteBatch(
                    Enumerable.Range(0, 200).Select(i => (long)i).ToArray());
            }
            writer.Close();
        }

        var report = ParquetTuningAdvisor.Analyze(new MemoryStream(stream.ToArray()), TuningGoal.Balanced);
        var rgRec = Assert.Single(
            report.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleRowGroupSizing);

        Assert.Null(rgRec.TargetColumn);
        Assert.Equal(3, rgRec.ObservedEvidence["numRowGroups"]);
        Assert.Equal(3, rgRec.ObservedEvidence["tooSmallRowGroupCount"]);
        var recommendedMaxRg = (long)rgRec.ObservedEvidence["recommendedMaxRowGroupLength"]!;
        var recommendedBatchSize = (long)rgRec.ObservedEvidence["recommendedWriteBatchSize"]!;
        Assert.True(recommendedMaxRg >= 4096);
        Assert.True(recommendedBatchSize >= 1024);

        Assert.Contains($"builder.MaxRowGroupLength({recommendedMaxRg});", rgRec.SuggestedBuilderCalls);
        Assert.Contains($"builder.WriteBatchSize({recommendedBatchSize});", rgRec.SuggestedBuilderCalls);

        using var tunedBuilder = new WriterPropertiesBuilder();
        report.ApplyTo(tunedBuilder);
        using var tunedProps = tunedBuilder.Build();
        Assert.Equal(recommendedMaxRg, tunedProps.MaxRowGroupLength);
        Assert.Equal(recommendedBatchSize, tunedProps.WriteBatchSize);

        // Also test LowMemory and FastSelectiveReads reader property actions
        var lowMemReport = ParquetTuningAdvisor.Analyze(new MemoryStream(stream.ToArray()), TuningGoal.LowMemory);
        using var lowMemReaderProps = ReaderProperties.GetDefaultReaderProperties();
        lowMemReaderProps.EnableBufferedStream();
        lowMemReport.ApplyTo(lowMemReaderProps);
        Assert.False(lowMemReaderProps.IsBufferedStreamEnabled);
        Assert.Equal(8192, lowMemReaderProps.BufferSize);

        var fastReadReport = ParquetTuningAdvisor.Analyze(new MemoryStream(stream.ToArray()), TuningGoal.FastSelectiveReads);
        using var fastReadReaderProps = ReaderProperties.GetDefaultReaderProperties();
        fastReadReport.ApplyTo(fastReadReaderProps);
        Assert.True(fastReadReaderProps.IsBufferedStreamEnabled);
        Assert.Equal(65536, fastReadReaderProps.BufferSize);
    }

    [Fact]
    public void Rule006_PointLookupIndexAndBloomFilter_RecommendsEnableOnHighCardAndDisableOnLowCard()
    {
        const int count = 400;
        var lowCardStatus = Enumerable.Range(0, count).Select(i => $"status_{i % 3}").ToArray();
        var highCardTraceId = Enumerable.Range(0, count)
            .Select(i => $"trace_{i:D6}_{Guid.NewGuid():N}")
            .ToArray();

        using var props = new WriterPropertiesBuilder()
            .Compression(Compression.Zstd)
            .EnableBloomFilter("low_card_status")
            .DisableBloomFilter("trace_id")
            .DisableWritePageIndex()
            .DictionaryPagesizeLimit(256)
            .DataPagesize(256)
            .WriteBatchSize(32)
            .Build();

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            stream,
            new Column[]
            {
                new Column<string>("low_card_status"),
                new Column<string>("trace_id")
            },
            logicalTypeFactory: null,
            props,
            leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.NextColumn().LogicalWriter<string>().WriteBatch(lowCardStatus);
            rg.NextColumn().LogicalWriter<string>().WriteBatch(highCardTraceId);
            writer.Close();
        }

        var report = ParquetTuningAdvisor.Analyze(new MemoryStream(stream.ToArray()), TuningGoal.FastSelectiveReads);

        var disableBloomRec = Assert.Single(
            report.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RulePointLookupIndexAndBloomFilter && r.TargetColumn == "low_card_status");
        Assert.Contains("builder.DisableBloomFilter(\"low_card_status\");", disableBloomRec.SuggestedBuilderCalls);

        var enableBloomRec = Assert.Single(
            report.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RulePointLookupIndexAndBloomFilter && r.TargetColumn == "trace_id");
        Assert.Contains("builder.EnableBloomFilter(\"trace_id\");", enableBloomRec.SuggestedBuilderCalls);
        Assert.Contains("builder.EnableWritePageIndex();", enableBloomRec.SuggestedBuilderCalls);
        Assert.Contains(enableBloomRec.SuggestedBuilderCalls, c => c.StartsWith("builder.BloomFilterNdv(\"trace_id\", ", StringComparison.Ordinal));

        using var tunedBuilder = new WriterPropertiesBuilder();
        report.ApplyTo(tunedBuilder);
        using var tunedProps = tunedBuilder.Build();
        Assert.False(tunedProps.BloomFilterEnabled("low_card_status"));
        Assert.True(tunedProps.BloomFilterEnabled("trace_id"));
        Assert.True(tunedProps.WritePageIndex);
    }

    [Fact]
    public void Rule007_CodecMismatch_RecommendsZstdOrSnappyInsteadOfUncompressedOrGzip()
    {
        const int count = 2000;
        var payloads = Enumerable.Range(0, count).Select(i => $"log_message_payload_{i % 50}_with_compressible_text").ToArray();
        var numbers = Enumerable.Range(0, count).Select(i => i * 10).ToArray();

        using var props = new WriterPropertiesBuilder()
            .Compression("uncompressed_col", Compression.Uncompressed)
            .Compression("gzip_col", Compression.Gzip)
            .Build();

        using var stream = new MemoryStream();
        using (var writer = new ParquetFileWriter(
            stream,
            new Column[]
            {
                new Column<string>("uncompressed_col"),
                new Column<int>("gzip_col")
            },
            logicalTypeFactory: null,
            props,
            leaveOpen: true))
        {
            using var rg = writer.AppendRowGroup();
            rg.NextColumn().LogicalWriter<string>().WriteBatch(payloads);
            rg.NextColumn().LogicalWriter<int>().WriteBatch(numbers);
            writer.Close();
        }

        // Under Balanced goal: both Uncompressed and Gzip recommend Zstd
        var balancedReport = ParquetTuningAdvisor.Analyze(new MemoryStream(stream.ToArray()), TuningGoal.Balanced);
        var uncompRec = Assert.Single(
            balancedReport.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleCodecSelection && r.TargetColumn == "uncompressed_col");
        var gzipRec = Assert.Single(
            balancedReport.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleCodecSelection && r.TargetColumn == "gzip_col");

        Assert.Equal("Zstd", uncompRec.ObservedEvidence["recommendedCompression"]);
        Assert.Contains("builder.Compression(\"uncompressed_col\", Compression.Zstd);", uncompRec.SuggestedBuilderCalls);

        Assert.Equal(TuningSeverity.High, gzipRec.Severity);
        Assert.Equal("Zstd", gzipRec.ObservedEvidence["recommendedCompression"]);
        Assert.Contains("builder.Compression(\"gzip_col\", Compression.Zstd);", gzipRec.SuggestedBuilderCalls);

        // Under MaxWriteThroughput goal: recommends Snappy
        var throughputReport = ParquetTuningAdvisor.Analyze(new MemoryStream(stream.ToArray()), TuningGoal.MaxWriteThroughput);
        var throughputUncompRec = Assert.Single(
            throughputReport.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleCodecSelection && r.TargetColumn == "uncompressed_col");
        Assert.Equal("Snappy", throughputUncompRec.ObservedEvidence["recommendedCompression"]);
        Assert.Contains("builder.Compression(\"uncompressed_col\", Compression.Snappy);", throughputUncompRec.SuggestedBuilderCalls);

        using var tunedBuilder = new WriterPropertiesBuilder();
        balancedReport.ApplyTo(tunedBuilder);
        using var tunedProps = tunedBuilder.Build();
        Assert.Equal(Compression.Zstd, tunedProps.Compression(new ColumnPath("uncompressed_col")));
        Assert.Equal(Compression.Zstd, tunedProps.Compression(new ColumnPath("gzip_col")));
    }

    [Fact]
    public void AnalyzeSample_InspectsArrowRecordBatchAndGeneratesRecommendations()
    {
        const int length = 128;

        var idBuilder = new Int64Array.Builder();
        var metricBuilder = new DoubleArray.Builder();
        var uuidStrBuilder = new StringArray.Builder();

        for (var i = 0; i < length; ++i)
        {
            idBuilder.Append(100_000L + i);
            metricBuilder.Append(42.5 + i * 0.01);
            uuidStrBuilder.Append($"req_{i:D4}_{Guid.NewGuid():N}");
        }

        var schema = new ArrowSchema.Builder()
            .Field(new Field("event_id", Int64Type.Default, nullable: false))
            .Field(new Field("cpu_usage", DoubleType.Default, nullable: false))
            .Field(new Field("request_uuid", StringType.Default, nullable: false))
            .Build();

        using var batch = new RecordBatch(
            schema,
            new IArrowArray[]
            {
                idBuilder.Build(),
                metricBuilder.Build(),
                uuidStrBuilder.Build()
            },
            length);

        var report = ParquetTuningAdvisor.AnalyzeSample(batch, TuningGoal.FastSelectiveReads);

        Assert.Equal(ParquetTuningAdvisor.CurrentSchemaVersion, report.SchemaVersion);
        Assert.Equal(TuningGoal.FastSelectiveReads, report.Goal);

        // High-cardinality request_uuid triggers PSR_TUNE_001 and PSR_TUNE_006
        Assert.Contains(
            report.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleUnproductiveDictionary && r.TargetColumn == "request_uuid");
        Assert.Contains(
            report.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RulePointLookupIndexAndBloomFilter && r.TargetColumn == "request_uuid");

        // Double cpu_usage triggers PSR_TUNE_002
        Assert.Contains(
            report.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleFloatingPointEncoding && r.TargetColumn == "cpu_usage");

        // Monotonic event_id triggers PSR_TUNE_003
        Assert.Contains(
            report.Recommendations,
            r => r.Code == ParquetTuningAdvisor.RuleMonotonicOrTemporalDeltaEncoding && r.TargetColumn == "event_id");
    }

    [Fact]
    public void ToCSharpBuilderCode_And_ToJson_ProduceDeterministicAgentFriendlyOutput()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            using var props = new WriterPropertiesBuilder()
                .Compression(Compression.Uncompressed)
                .DisableDictionary()
                .Build();

            using (var writer = new ParquetFileWriter(
                tempFile,
                new Column[]
                {
                    new Column<long>("user_id"),
                    new Column<double>("latency_ms")
                },
                logicalTypeFactory: null,
                props))
            {
                using var rg = writer.AppendRowGroup();
                rg.NextColumn().LogicalWriter<long>().WriteBatch(Enumerable.Range(0, 1000).Select(i => (long)i).ToArray());
                rg.NextColumn().LogicalWriter<double>().WriteBatch(Enumerable.Range(0, 1000).Select(i => i * 0.5).ToArray());
                writer.Close();
            }

            var reportFromPath = ParquetTuningAdvisor.Analyze(tempFile, TuningGoal.Balanced);
            using var reader = new ParquetFileReader(tempFile);
            var reportFromReader = ParquetTuningAdvisor.Analyze(reader, TuningGoal.Balanced);
            using var meta = reader.FileMetaData;
            var reportFromMeta = ParquetTuningAdvisor.Analyze(meta, TuningGoal.Balanced);

            var jsonIndented = reportFromPath.ToJson(indented: true);
            var jsonCompact = reportFromPath.ToJson(indented: false);
            Assert.Equal(jsonIndented, reportFromReader.ToJson(indented: true));
            Assert.Equal(jsonIndented, reportFromMeta.ToJson(indented: true));
            Assert.Contains("\n", jsonIndented, StringComparison.Ordinal);
            Assert.DoesNotContain("\n", jsonCompact, StringComparison.Ordinal);

            // Verify JSON structure and absence of delegates
            using var doc = JsonDocument.Parse(jsonIndented);
            var root = doc.RootElement;
            Assert.Equal("1.0", root.GetProperty("schemaVersion").GetString());
            Assert.Equal("Balanced", root.GetProperty("goal").GetString());
            var recs = root.GetProperty("recommendations");
            Assert.True(recs.GetArrayLength() >= 2);

            foreach (var elem in recs.EnumerateArray())
            {
                Assert.True(elem.TryGetProperty("code", out _));
                Assert.True(elem.TryGetProperty("title", out _));
                Assert.True(elem.TryGetProperty("severity", out _));
                Assert.True(elem.TryGetProperty("impact", out _));
                Assert.True(elem.TryGetProperty("goal", out _));
                Assert.True(elem.TryGetProperty("rationale", out _));
                Assert.True(elem.TryGetProperty("observedEvidence", out _));
                Assert.True(elem.TryGetProperty("suggestedBuilderCalls", out _));
                Assert.False(elem.TryGetProperty("writerBuilderAction", out _));
                Assert.False(elem.TryGetProperty("readerPropertiesAction", out _));
            }

            // Verify ToCSharpBuilderCode formatting and custom variable name support
            var codeDefault = reportFromPath.ToCSharpBuilderCode();
            Assert.Contains("builder.Encoding(\"latency_ms\", Encoding.Alp);", codeDefault, StringComparison.Ordinal);
            Assert.Contains("builder.Encoding(\"user_id\", Encoding.DeltaBinaryPacked);", codeDefault, StringComparison.Ordinal);
            Assert.Contains("builder.Compression(\"latency_ms\", Compression.Zstd);", codeDefault, StringComparison.Ordinal);

            var codeCustomVar = reportFromPath.ToCSharpBuilderCode("writerBuilder");
            Assert.Contains("writerBuilder.Encoding(\"latency_ms\", Encoding.Alp);", codeCustomVar, StringComparison.Ordinal);
            Assert.DoesNotContain("builder.", codeCustomVar, StringComparison.Ordinal);

            // Verify empty report message
            var emptyReport = ParquetTuningAdvisor.Analyze(new ParquetFileInspectionReport());
            Assert.Empty(emptyReport.Recommendations);
            Assert.Equal("// No tuning changes recommended for goal 'Balanced'.", emptyReport.ToCSharpBuilderCode());
        }
        finally
        {
            File.Delete(tempFile);
        }
    }
}
