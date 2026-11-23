using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Apache.Arrow;

namespace ParquetSharpRust;

public enum TuningGoal
{
    Balanced,
    MaxWriteThroughput,
    MinFileSize,
    FastSelectiveReads,
    LowMemory
}

public enum TuningSeverity
{
    Low,
    Medium,
    High
}

public enum TuningImpact
{
    Low,
    Medium,
    High
}

public sealed class TuningRecommendation
{
    public string Code { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string? TargetColumn { get; init; }
    public TuningSeverity Severity { get; init; }
    public TuningImpact Impact { get; init; }
    public TuningGoal Goal { get; init; }
    public string Rationale { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, object?> ObservedEvidence { get; init; } =
        new Dictionary<string, object?>(StringComparer.Ordinal);
    public IReadOnlyList<string> SuggestedBuilderCalls { get; init; } = System.Array.Empty<string>();
    public IReadOnlyList<string> SuggestedReaderBuilderCalls { get; init; } = System.Array.Empty<string>();

    [JsonIgnore]
    public Action<WriterPropertiesBuilder>? WriterBuilderAction { get; init; }

    [JsonIgnore]
    public Action<ReaderProperties>? ReaderPropertiesAction { get; init; }
}

public sealed class ParquetTuningReport
{
    private static readonly JsonSerializerOptions IndentedJsonOptions = CreateJsonOptions(indented: true);
    private static readonly JsonSerializerOptions CompactJsonOptions = CreateJsonOptions(indented: false);

    public string SchemaVersion { get; init; } = ParquetTuningAdvisor.CurrentSchemaVersion;
    public TuningGoal Goal { get; init; } = TuningGoal.Balanced;
    public IReadOnlyList<TuningRecommendation> Recommendations { get; init; } = System.Array.Empty<TuningRecommendation>();

    public void ApplyTo(WriterPropertiesBuilder builder)
    {
        if (builder == null) throw new ArgumentNullException(nameof(builder));

        // Sort so file-wide recommendations (TargetColumn == null) apply before per-column overrides,
        // preventing file-wide settings like DisableBloomFilter() or DisableDictionary() from clobbering
        // column-specific settings or vice versa, while keeping per-column calls deterministic.
        var ordered = Recommendations
            .Where(r => r.WriterBuilderAction != null)
            .OrderBy(r => r.TargetColumn != null ? 1 : 0)
            .ThenBy(r => r.Code, StringComparer.Ordinal)
            .ThenBy(r => r.TargetColumn ?? string.Empty, StringComparer.Ordinal);

        foreach (var recommendation in ordered)
        {
            recommendation.WriterBuilderAction!(builder);
        }
    }

    public void ApplyTo(ReaderProperties readerProperties)
    {
        if (readerProperties == null) throw new ArgumentNullException(nameof(readerProperties));

        foreach (var recommendation in Recommendations)
        {
            recommendation.ReaderPropertiesAction?.Invoke(readerProperties);
        }
    }

    public string ToCSharpBuilderCode(string builderVariableName = "builder")
    {
        if (string.IsNullOrWhiteSpace(builderVariableName))
            throw new ArgumentException("Builder variable name cannot be null or whitespace.", nameof(builderVariableName));

        var lines = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        var ordered = Recommendations
            .OrderBy(r => r.TargetColumn != null ? 1 : 0)
            .ThenBy(r => r.Code, StringComparer.Ordinal)
            .ThenBy(r => r.TargetColumn ?? string.Empty, StringComparer.Ordinal);

        foreach (var rec in ordered)
        {
            foreach (var call in rec.SuggestedBuilderCalls)
            {
                if (string.IsNullOrWhiteSpace(call)) continue;

                var normalized = NormalizeBuilderCall(call, builderVariableName);
                if (seen.Add(normalized))
                {
                    lines.Add(normalized);
                }
            }
        }

        if (lines.Count == 0)
        {
            return $"// No tuning changes recommended for goal '{Goal}'.";
        }

        var sb = new StringBuilder();
        for (var i = 0; i < lines.Count; ++i)
        {
            if (i > 0) sb.Append('\n');
            sb.Append(lines[i]);
        }
        return sb.ToString();
    }

    public string ToJson(bool indented = true) =>
        JsonSerializer.Serialize(this, indented ? IndentedJsonOptions : CompactJsonOptions);

    private static string NormalizeBuilderCall(string call, string builderVariableName)
    {
        var trimmed = call.Trim();
        if (!trimmed.EndsWith(";", StringComparison.Ordinal))
        {
            trimmed += ";";
        }

        if (builderVariableName != "builder" && trimmed.StartsWith("builder.", StringComparison.Ordinal))
        {
            trimmed = builderVariableName + trimmed.Substring("builder".Length);
        }
        else if (trimmed.StartsWith(".", StringComparison.Ordinal))
        {
            trimmed = builderVariableName + trimmed;
        }

        return trimmed;
    }

    private static JsonSerializerOptions CreateJsonOptions(bool indented)
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = indented,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}

public static class ParquetTuningAdvisor
{
    public const string CurrentSchemaVersion = "1.0";

    // Rule codes
    public const string RuleUnproductiveDictionary = "PSR_TUNE_001";
    public const string RuleFloatingPointEncoding = "PSR_TUNE_002";
    public const string RuleMonotonicOrTemporalDeltaEncoding = "PSR_TUNE_003";
    public const string RuleDecimalStorageWidth = "PSR_TUNE_004";
    public const string RuleRowGroupSizing = "PSR_TUNE_005";
    public const string RulePointLookupIndexAndBloomFilter = "PSR_TUNE_006";
    public const string RuleCodecSelection = "PSR_TUNE_007";

    // Deterministic thresholds
    public const double DictionaryFallbackThreshold = 0.25;
    public const double HighDictionaryFallbackThreshold = 0.50;
    public const int MaxIntegerDecimalPrecision = 18;
    public const long TargetRowGroupUncompressedBytes = 64L * 1024 * 1024;
    public const long LowMemoryTargetRowGroupUncompressedBytes = 16L * 1024 * 1024;
    public const long MinColumnBytesForCodecRecommendation = 4096;

    public static ParquetTuningReport Analyze(
        string filePath,
        TuningGoal goal = TuningGoal.Balanced)
    {
        if (filePath == null) throw new ArgumentNullException(nameof(filePath));
        using var reader = new ParquetFileReader(filePath);
        return Analyze(reader, goal);
    }

    public static ParquetTuningReport Analyze(
        string filePath,
        ReaderProperties readerProperties,
        TuningGoal goal = TuningGoal.Balanced)
    {
        if (filePath == null) throw new ArgumentNullException(nameof(filePath));
        if (readerProperties == null) throw new ArgumentNullException(nameof(readerProperties));
        using var reader = new ParquetFileReader(filePath, readerProperties);
        return Analyze(reader, goal);
    }

    public static ParquetTuningReport Analyze(
        Stream stream,
        TuningGoal goal = TuningGoal.Balanced,
        bool leaveOpen = true)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        using var reader = new ParquetFileReader(stream, leaveOpen: leaveOpen);
        return Analyze(reader, goal);
    }

    public static ParquetTuningReport Analyze(
        ParquetFileReader reader,
        TuningGoal goal = TuningGoal.Balanced)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));
        var inspection = ParquetInspector.Inspect(
            reader,
            new ParquetInspectionOptions
            {
                IncludeColumnStatisticsValues = false,
                IncludeKeyValueMetadata = false,
                IncludePageIndexSummary = true
            });
        return Analyze(inspection, goal);
    }

    public static ParquetTuningReport Analyze(
        FileMetaData metaData,
        TuningGoal goal = TuningGoal.Balanced)
    {
        if (metaData == null) throw new ArgumentNullException(nameof(metaData));
        var inspection = ParquetInspector.Inspect(
            metaData,
            new ParquetInspectionOptions
            {
                IncludeColumnStatisticsValues = false,
                IncludeKeyValueMetadata = false,
                IncludePageIndexSummary = true
            });
        return Analyze(inspection, goal);
    }

    public static ParquetTuningReport Analyze(
        ParquetFileInspectionReport inspection,
        TuningGoal goal = TuningGoal.Balanced)
    {
        if (inspection == null) throw new ArgumentNullException(nameof(inspection));
        if (!Enum.IsDefined(goal)) throw new ArgumentOutOfRangeException(nameof(goal));

        var recommendations = new List<TuningRecommendation>();

        EvaluateRule001UnproductiveDictionary(inspection, goal, recommendations);
        EvaluateRule002FloatingPointEncoding(inspection, goal, recommendations);
        EvaluateRule003IntegerAndTemporalDeltaEncoding(inspection, goal, recommendations);
        EvaluateRule004DecimalStorageWidth(inspection, goal, recommendations);
        EvaluateRule005RowGroupSizing(inspection, goal, recommendations);
        EvaluateRule006PointLookupIndexAndBloomFilter(inspection, goal, recommendations);
        EvaluateRule007CodecMismatch(inspection, goal, recommendations);

        return new ParquetTuningReport
        {
            SchemaVersion = CurrentSchemaVersion,
            Goal = goal,
            Recommendations = recommendations
        };
    }

    public static ParquetTuningReport AnalyzeSample(
        RecordBatch sampleBatch,
        TuningGoal goal = TuningGoal.Balanced)
    {
        if (sampleBatch == null) throw new ArgumentNullException(nameof(sampleBatch));
        if (!Enum.IsDefined(goal)) throw new ArgumentOutOfRangeException(nameof(goal));

        // Write the sample RecordBatch to an in-memory Parquet stream using default properties
        // with a modest data/dictionary page size so dictionary fallback and page encoding stats
        // are observable even on compact sample batches.
        using var stream = new MemoryStream();
        using (var defaultBuilder = new WriterPropertiesBuilder()
            .Compression(Compression.Snappy)
            .DataPagesize(1024)
            .DictionaryPagesizeLimit(1024)
            .WriteBatchSize(Math.Max(1, Math.Min(1024, sampleBatch.Length))))
        using (var props = defaultBuilder.Build())
        using (var writer = new Arrow.FileWriter(stream, sampleBatch.Schema, props, leaveOpen: true))
        {
            writer.WriteRecordBatch(sampleBatch);
            writer.Close();
        }

        stream.Position = 0;
        var inspection = ParquetInspector.Inspect(stream, leaveOpen: true);
        var baseReport = Analyze(inspection, goal);

        // Augment with direct Arrow sample observations (e.g. high-cardinality strings or monotonic integers
        // in tiny sample batches where a 1 KB dictionary page did not yet overflow).
        var recommendations = new List<TuningRecommendation>(baseReport.Recommendations);
        SupplementFromArrowSample(sampleBatch, inspection, goal, recommendations);

        return new ParquetTuningReport
        {
            SchemaVersion = CurrentSchemaVersion,
            Goal = goal,
            Recommendations = recommendations
        };
    }

    private static void EvaluateRule001UnproductiveDictionary(
        ParquetFileInspectionReport inspection,
        TuningGoal goal,
        List<TuningRecommendation> recommendations)
    {
        foreach (var col in inspection.Columns)
        {
            if (!col.HasDictionaryFallback || col.DictionaryFallbackRatio < DictionaryFallbackThreshold)
            {
                continue;
            }

            var path = col.ColumnPath;
            var isHighFallback = col.DictionaryFallbackRatio >= HighDictionaryFallbackThreshold;
            var severity = isHighFallback ? TuningSeverity.High : TuningSeverity.Medium;

            var evidence = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["columnPath"] = path,
                ["physicalType"] = col.PhysicalType.ToString(),
                ["logicalType"] = col.LogicalType,
                ["dictionaryPageCount"] = col.DictionaryPageCount,
                ["dictionaryDataPageCount"] = col.DictionaryDataPageCount,
                ["fallbackPlainDataPageCount"] = col.FallbackPlainDataPageCount,
                ["dictionaryFallbackRatio"] = Math.Round(col.DictionaryFallbackRatio, 4),
                ["totalValues"] = col.TotalValues,
                ["totalUncompressedBytes"] = col.TotalUncompressedBytes
            };

            if (goal == TuningGoal.MinFileSize && !isHighFallback)
            {
                const long expandedDictLimit = 2L * 1024 * 1024;
                var call = FormattableString.Invariant($"builder.DictionaryPagesizeLimit({expandedDictLimit});");
                recommendations.Add(new TuningRecommendation
                {
                    Code = RuleUnproductiveDictionary,
                    Title = "Increase dictionary page size limit or disable unproductive dictionary",
                    TargetColumn = path,
                    Severity = severity,
                    Impact = severity == TuningSeverity.High ? TuningImpact.High : TuningImpact.Medium,
                    Goal = goal,
                    Rationale = FormattableString.Invariant(
                        $"Column '{path}' has dictionary encoding enabled, but {col.DictionaryFallbackRatio:P1} of its data pages ({col.FallbackPlainDataPageCount} of {col.DictionaryDataPageCount + col.FallbackPlainDataPageCount}) fell back to PLAIN encoding. For {goal}, increasing DictionaryPagesizeLimit preserves dictionary compression when cardinality is bounded; otherwise disable dictionary on '{path}'."),
                    ObservedEvidence = evidence,
                    SuggestedBuilderCalls = new[]
                    {
                        call
                    },
                    WriterBuilderAction = b => b.DictionaryPagesizeLimit(expandedDictLimit)
                });
            }
            else
            {
                var escapedPath = EscapeCSharpString(path);
                var disableCall = $"builder.DisableDictionary(\"{escapedPath}\");";
                recommendations.Add(new TuningRecommendation
                {
                    Code = RuleUnproductiveDictionary,
                    Title = "Disable unproductive dictionary encoding on high-cardinality column",
                    TargetColumn = path,
                    Severity = severity,
                    Impact = severity == TuningSeverity.High ? TuningImpact.High : TuningImpact.Medium,
                    Goal = goal,
                    Rationale = FormattableString.Invariant(
                        $"Column '{path}' has dictionary encoding enabled, but {col.DictionaryFallbackRatio:P1} of its data pages ({col.FallbackPlainDataPageCount} of {col.DictionaryDataPageCount + col.FallbackPlainDataPageCount}) fell back to PLAIN encoding, wasting CPU and native hash-table memory before falling back."),
                    ObservedEvidence = evidence,
                    SuggestedBuilderCalls = new[]
                    {
                        disableCall
                    },
                    WriterBuilderAction = b => b.DisableDictionary(path)
                });
            }
        }
    }

    private static void EvaluateRule002FloatingPointEncoding(
        ParquetFileInspectionReport inspection,
        TuningGoal goal,
        List<TuningRecommendation> recommendations)
    {
        foreach (var col in inspection.Columns)
        {
            if (col.PhysicalType is not (PhysicalType.Float or PhysicalType.Double))
            {
                continue;
            }

            if (col.TotalValues <= 0)
            {
                continue;
            }

            var hasSpecializedFloatEncoding = col.Encodings.Contains(Encoding.Alp)
                || col.Encodings.Contains(Encoding.ByteStreamSplit);
            if (hasSpecializedFloatEncoding)
            {
                continue;
            }

            // Dictionary dominance means dictionary encoding succeeded without fallback (and no plain data pages).
            var isDictionaryDominant = col.DictionaryPageCount > 0
                && col.DictionaryDataPageCount > 0
                && col.PlainDataPageCount == 0
                && !col.HasDictionaryFallback;
            if (isDictionaryDominant)
            {
                continue;
            }

            var usesPlain = col.PlainDataPageCount > 0
                || col.Encodings.Contains(Encoding.Plain)
                || col.HasDictionaryFallback;
            if (!usesPlain)
            {
                continue;
            }

            var path = col.ColumnPath;
            var escapedPath = EscapeCSharpString(path);

            // Choose ALP vs ByteStreamSplit based on goal:
            // - MinFileSize / Balanced / LowMemory: ALP offers high lossless compression for decimal-like/time-series floats.
            // - MaxWriteThroughput / FastSelectiveReads: ByteStreamSplit pairs well with fast codecs (Snappy/Lz4/Zstd).
            var recommendedEncoding = goal is TuningGoal.MaxWriteThroughput or TuningGoal.FastSelectiveReads
                ? Encoding.ByteStreamSplit
                : Encoding.Alp;

            var severity = col.FileSizeSharePercent >= 20.0 || col.TotalUncompressedBytes >= 64 * 1024
                ? TuningSeverity.High
                : TuningSeverity.Medium;

            var evidence = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["columnPath"] = path,
                ["physicalType"] = col.PhysicalType.ToString(),
                ["currentEncodings"] = col.Encodings.Select(e => e.ToString()).ToArray(),
                ["plainDataPageCount"] = col.PlainDataPageCount,
                ["dictionaryDataPageCount"] = col.DictionaryDataPageCount,
                ["dictionaryFallbackRatio"] = Math.Round(col.DictionaryFallbackRatio, 4),
                ["compressionRatio"] = Math.Round(col.CompressionRatio, 4),
                ["fileSizeSharePercent"] = Math.Round(col.FileSizeSharePercent, 2),
                ["recommendedEncoding"] = recommendedEncoding.ToString()
            };

            var calls = new List<string>
            {
                $"builder.DisableDictionary(\"{escapedPath}\");",
                $"builder.Encoding(\"{escapedPath}\", Encoding.{recommendedEncoding});"
            };

            recommendations.Add(new TuningRecommendation
            {
                Code = RuleFloatingPointEncoding,
                Title = $"Use specialized floating-point encoding ({recommendedEncoding}) instead of PLAIN",
                TargetColumn = path,
                Severity = severity,
                Impact = severity == TuningSeverity.High ? TuningImpact.High : TuningImpact.Medium,
                Goal = goal,
                Rationale = FormattableString.Invariant(
                    $"Floating-point column '{path}' ({col.PhysicalType}) uses PLAIN encoding without dictionary dominance (compression ratio {col.CompressionRatio:F2}x). Disabling dictionary and using Encoding.{recommendedEncoding} (or Encoding.{(recommendedEncoding == Encoding.Alp ? Encoding.ByteStreamSplit : Encoding.Alp)}) significantly improves compression ratio and write throughput."),
                ObservedEvidence = evidence,
                SuggestedBuilderCalls = calls,
                WriterBuilderAction = b =>
                {
                    b.DisableDictionary(path);
                    b.Encoding(path, recommendedEncoding);
                }
            });
        }
    }

    private static void EvaluateRule003IntegerAndTemporalDeltaEncoding(
        ParquetFileInspectionReport inspection,
        TuningGoal goal,
        List<TuningRecommendation> recommendations)
    {
        foreach (var col in inspection.Columns)
        {
            if (col.PhysicalType is not (PhysicalType.Int32 or PhysicalType.Int64))
            {
                continue;
            }

            if (col.TotalValues <= 0)
            {
                continue;
            }

            if (col.Encodings.Contains(Encoding.DeltaBinaryPacked))
            {
                continue;
            }

            // Skip Decimal columns stored as Int32/Int64 unless they are explicitly ID/temporal or high fallback
            if (col.LogicalType.StartsWith("Decimal(", StringComparison.Ordinal))
            {
                continue;
            }

            var isTemporalLogicalType = col.LogicalType.StartsWith("Timestamp(", StringComparison.Ordinal)
                || col.LogicalType.StartsWith("Time(", StringComparison.Ordinal)
                || string.Equals(col.LogicalType, "Date", StringComparison.Ordinal);

            var isIdOrSequenceName = IsTemporalOrMonotonicColumnName(col.ColumnName, col.ColumnPath);
            var isSortedBoundary = col.PageIndexSummary?.BoundaryOrder is BoundaryOrder.Ascending or BoundaryOrder.Descending;

            // Dictionary dominance without fallback on non-temporal, non-ID columns is already compact.
            var isDictionaryDominant = col.DictionaryPageCount > 0
                && col.DictionaryDataPageCount > 0
                && col.PlainDataPageCount == 0
                && !col.HasDictionaryFallback;

            var usesPlainOrFallback = col.PlainDataPageCount > 0
                || col.HasDictionaryFallback
                || col.Encodings.Contains(Encoding.Plain);

            if (!usesPlainOrFallback && !isTemporalLogicalType && !isIdOrSequenceName && !isSortedBoundary)
            {
                continue;
            }

            if (isDictionaryDominant && !isTemporalLogicalType && !isSortedBoundary)
            {
                continue;
            }

            var path = col.ColumnPath;
            var escapedPath = EscapeCSharpString(path);
            var severity = isTemporalLogicalType || isSortedBoundary || col.HasDictionaryFallback
                ? TuningSeverity.High
                : TuningSeverity.Medium;

            var evidence = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["columnPath"] = path,
                ["physicalType"] = col.PhysicalType.ToString(),
                ["logicalType"] = col.LogicalType,
                ["isTemporalLogicalType"] = isTemporalLogicalType,
                ["isIdentifierOrSequenceName"] = isIdOrSequenceName,
                ["boundaryOrder"] = col.PageIndexSummary?.BoundaryOrder?.ToString(),
                ["currentEncodings"] = col.Encodings.Select(e => e.ToString()).ToArray(),
                ["plainDataPageCount"] = col.PlainDataPageCount,
                ["dictionaryFallbackRatio"] = Math.Round(col.DictionaryFallbackRatio, 4),
                ["recommendedEncoding"] = nameof(Encoding.DeltaBinaryPacked)
            };

            recommendations.Add(new TuningRecommendation
            {
                Code = RuleMonotonicOrTemporalDeltaEncoding,
                Title = "Use DeltaBinaryPacked encoding for integer/temporal column",
                TargetColumn = path,
                Severity = severity,
                Impact = severity == TuningSeverity.High ? TuningImpact.High : TuningImpact.Medium,
                Goal = goal,
                Rationale = FormattableString.Invariant(
                    $"Column '{path}' ({col.PhysicalType}, LogicalType={col.LogicalType}) uses PLAIN/dictionary encoding. Using Encoding.DeltaBinaryPacked with dictionary disabled bit-packs frame-of-reference deltas for monotonic, narrow-range, or timestamp/ID integers."),
                ObservedEvidence = evidence,
                SuggestedBuilderCalls = new[]
                {
                    $"builder.DisableDictionary(\"{escapedPath}\");",
                    $"builder.Encoding(\"{escapedPath}\", Encoding.DeltaBinaryPacked);"
                },
                WriterBuilderAction = b =>
                {
                    b.DisableDictionary(path);
                    b.Encoding(path, Encoding.DeltaBinaryPacked);
                }
            });
        }
    }

    private static void EvaluateRule004DecimalStorageWidth(
        ParquetFileInspectionReport inspection,
        TuningGoal goal,
        List<TuningRecommendation> recommendations)
    {
        var eligibleDecimalColumns = new List<(ColumnInspectionSummary Column, int Precision, int Scale)>();

        foreach (var col in inspection.Columns)
        {
            if (col.PhysicalType != PhysicalType.FixedLenByteArray && col.PhysicalType != PhysicalType.ByteArray)
            {
                continue;
            }

            if (TryParseDecimalLogicalType(col.LogicalType, out var precision, out var scale)
                && precision >= 1
                && precision <= MaxIntegerDecimalPrecision)
            {
                eligibleDecimalColumns.Add((col, precision, scale));
            }
        }

        if (eligibleDecimalColumns.Count == 0)
        {
            return;
        }

        foreach (var (col, precision, scale) in eligibleDecimalColumns)
        {
            var targetPhysicalType = precision <= 9 ? PhysicalType.Int32 : PhysicalType.Int64;
            var path = col.ColumnPath;
            var evidence = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["columnPath"] = path,
                ["currentPhysicalType"] = col.PhysicalType.ToString(),
                ["recommendedPhysicalType"] = targetPhysicalType.ToString(),
                ["logicalType"] = col.LogicalType,
                ["decimalPrecision"] = precision,
                ["decimalScale"] = scale,
                ["averageUncompressedBytesPerValue"] = Math.Round(col.AverageUncompressedBytesPerValue, 2),
                ["totalUncompressedBytes"] = col.TotalUncompressedBytes
            };

            recommendations.Add(new TuningRecommendation
            {
                Code = RuleDecimalStorageWidth,
                Title = "Store small/medium precision Decimal column as compact integer",
                TargetColumn = path,
                Severity = TuningSeverity.High,
                Impact = TuningImpact.High,
                Goal = goal,
                Rationale = FormattableString.Invariant(
                    $"Column '{path}' has {col.LogicalType} (precision {precision} <= {MaxIntegerDecimalPrecision}) but is stored as {col.PhysicalType}. Enabling builder.EnableStoreDecimalAsInteger() stores precision <= 9 as Int32 (4 bytes) and precision <= 18 as Int64 (8 bytes), accelerating both encoding and decoding."),
                ObservedEvidence = evidence,
                SuggestedBuilderCalls = new[]
                {
                    "builder.EnableStoreDecimalAsInteger();"
                },
                WriterBuilderAction = b => b.EnableStoreDecimalAsInteger()
            });
        }
    }

    private static void EvaluateRule005RowGroupSizing(
        ParquetFileInspectionReport inspection,
        TuningGoal goal,
        List<TuningRecommendation> recommendations)
    {
        if (inspection.NumRowGroups <= 0 || inspection.NumRows <= 0)
        {
            return;
        }

        var avgUncompressedPerRg = (double)inspection.TotalUncompressedBytes / inspection.NumRowGroups;
        var avgBytesPerRow = inspection.TotalUncompressedBytes > 0
            ? (double)inspection.TotalUncompressedBytes / inspection.NumRows
            : 0.0;
        var avgColumnChunkUncompressedBytes = inspection.NumColumns > 0
            ? avgUncompressedPerRg / inspection.NumColumns
            : avgUncompressedPerRg;

        var isMultipleUndersized = inspection.NumRowGroups > 1
            && (avgUncompressedPerRg < ParquetInspector.MinRecommendedRowGroupUncompressedBytes
                || inspection.TooSmallRowGroupCount > 0);
        var isOversized = inspection.TooLargeRowGroupCount > 0
            || avgUncompressedPerRg > ParquetInspector.MaxRecommendedRowGroupUncompressedBytes;
        var isWideSchemaTinyChunks = inspection.NumColumns >= 32
            && avgColumnChunkUncompressedBytes > 0
            && avgColumnChunkUncompressedBytes < 256 * 1024;
        var isLowMemoryOversized = goal == TuningGoal.LowMemory
            && avgUncompressedPerRg > LowMemoryTargetRowGroupUncompressedBytes * 2;

        if (!isMultipleUndersized && !isOversized && !isWideSchemaTinyChunks && !isLowMemoryOversized)
        {
            return;
        }

        var targetRowGroupBytes = goal switch
        {
            TuningGoal.LowMemory => LowMemoryTargetRowGroupUncompressedBytes,
            TuningGoal.FastSelectiveReads => 32L * 1024 * 1024,
            TuningGoal.MinFileSize => 128L * 1024 * 1024,
            _ => TargetRowGroupUncompressedBytes
        };

        var effectiveBytesPerRow = Math.Max(1.0, avgBytesPerRow);
        var rawRecommendedRows = (long)Math.Round(targetRowGroupBytes / effectiveBytesPerRow);
        var recommendedMaxRowGroupLength = ClampRowGroupLength(rawRecommendedRows);

        var recommendedWriteBatchSize = CalculateRecommendedWriteBatchSize(
            effectiveBytesPerRow,
            inspection.NumColumns,
            goal,
            recommendedMaxRowGroupLength);

        var severity = isOversized || (inspection.NumRowGroups >= 4 && avgUncompressedPerRg < 1024 * 1024)
            ? TuningSeverity.High
            : TuningSeverity.Medium;

        var issueReason = isOversized || isLowMemoryOversized
            ? FormattableString.Invariant($"Row groups are oversized (average uncompressed size {avgUncompressedPerRg / (1024.0 * 1024.0):F2} MB, max {inspection.MaxUncompressedBytes / (1024.0 * 1024.0):F2} MB), increasing peak memory footprint.")
            : isWideSchemaTinyChunks
                ? FormattableString.Invariant($"Wide schema ({inspection.NumColumns} columns) produces tiny average column chunks ({avgColumnChunkUncompressedBytes / 1024.0:F1} KB uncompressed per chunk).")
                : FormattableString.Invariant($"File contains {inspection.NumRowGroups} row groups with average uncompressed size {avgUncompressedPerRg / (1024.0 * 1024.0):F2} MB (< 16 MB recommended minimum), degrading compression ratio and increasing metadata overhead.");

        var evidence = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["numRowGroups"] = inspection.NumRowGroups,
            ["numRows"] = inspection.NumRows,
            ["numColumns"] = inspection.NumColumns,
            ["averageRowGroupUncompressedBytes"] = (long)Math.Round(avgUncompressedPerRg),
            ["medianRowGroupUncompressedBytes"] = (long)Math.Round(inspection.MedianUncompressedBytes),
            ["minRowGroupUncompressedBytes"] = inspection.MinUncompressedBytes,
            ["maxRowGroupUncompressedBytes"] = inspection.MaxUncompressedBytes,
            ["averageUncompressedBytesPerRow"] = Math.Round(avgBytesPerRow, 2),
            ["averageColumnChunkUncompressedBytes"] = (long)Math.Round(avgColumnChunkUncompressedBytes),
            ["tooSmallRowGroupCount"] = inspection.TooSmallRowGroupCount,
            ["tooLargeRowGroupCount"] = inspection.TooLargeRowGroupCount,
            ["hasTrailingTinyRowGroup"] = inspection.HasTrailingTinyRowGroup,
            ["recommendedMaxRowGroupLength"] = recommendedMaxRowGroupLength,
            ["recommendedWriteBatchSize"] = recommendedWriteBatchSize
        };

        var maxRgCall = FormattableString.Invariant($"builder.MaxRowGroupLength({recommendedMaxRowGroupLength});");
        var batchSizeCall = FormattableString.Invariant($"builder.WriteBatchSize({recommendedWriteBatchSize});");

        var readerCalls = new List<string>();
        Action<ReaderProperties>? readerAction = null;
        if (goal == TuningGoal.LowMemory)
        {
            readerCalls.Add("readerProperties.DisableBufferedStream();");
            readerCalls.Add("readerProperties.BufferSize = 8192;");
            readerAction = rp =>
            {
                rp.DisableBufferedStream();
                rp.BufferSize = 8192;
            };
        }
        else if (goal == TuningGoal.FastSelectiveReads)
        {
            readerCalls.Add("readerProperties.EnableBufferedStream();");
            readerCalls.Add("readerProperties.BufferSize = 65536;");
            readerAction = rp =>
            {
                rp.EnableBufferedStream();
                rp.BufferSize = 65536;
            };
        }

        recommendations.Add(new TuningRecommendation
        {
            Code = RuleRowGroupSizing,
            Title = "Adjust MaxRowGroupLength and WriteBatchSize for workload row width",
            TargetColumn = null,
            Severity = severity,
            Impact = severity == TuningSeverity.High ? TuningImpact.High : TuningImpact.Medium,
            Goal = goal,
            Rationale = FormattableString.Invariant(
                $"{issueReason} Based on ~{effectiveBytesPerRow:F1} uncompressed bytes/row, setting MaxRowGroupLength({recommendedMaxRowGroupLength}) and WriteBatchSize({recommendedWriteBatchSize}) targets ~{targetRowGroupBytes / (1024 * 1024)} MB row groups."),
            ObservedEvidence = evidence,
            SuggestedBuilderCalls = new[]
            {
                maxRgCall,
                batchSizeCall
            },
            SuggestedReaderBuilderCalls = readerCalls,
            WriterBuilderAction = b =>
            {
                b.MaxRowGroupLength(recommendedMaxRowGroupLength);
                b.WriteBatchSize(recommendedWriteBatchSize);
            },
            ReaderPropertiesAction = readerAction
        });
    }

    private static void EvaluateRule006PointLookupIndexAndBloomFilter(
        ParquetFileInspectionReport inspection,
        TuningGoal goal,
        List<TuningRecommendation> recommendations)
    {
        foreach (var col in inspection.Columns)
        {
            if (col.TotalValues <= 0)
            {
                continue;
            }

            var path = col.ColumnPath;
            var escapedPath = EscapeCSharpString(path);

            var isLowCardinality = col.DictionaryPageCount > 0
                && col.DictionaryDataPageCount > 0
                && col.PlainDataPageCount == 0
                && !col.HasDictionaryFallback
                && (col.DistinctCount is null or <= 256);

            // Case A: Low-cardinality dictionary-encoded column has BloomFilter enabled -> wastes space and hashing CPU.
            if (col.HasBloomFilter && (isLowCardinality || goal is TuningGoal.MinFileSize or TuningGoal.LowMemory or TuningGoal.MaxWriteThroughput))
            {
                if (isLowCardinality || goal is TuningGoal.LowMemory or TuningGoal.MaxWriteThroughput)
                {
                    var evidence = new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["columnPath"] = path,
                        ["physicalType"] = col.PhysicalType.ToString(),
                        ["logicalType"] = col.LogicalType,
                        ["hasBloomFilter"] = col.HasBloomFilter,
                        ["bloomFilterBytes"] = col.BloomFilterBytes,
                        ["isLowCardinalityDictionaryColumn"] = isLowCardinality,
                        ["dictionaryDataPageCount"] = col.DictionaryDataPageCount,
                        ["plainDataPageCount"] = col.PlainDataPageCount
                    };

                    recommendations.Add(new TuningRecommendation
                    {
                        Code = RulePointLookupIndexAndBloomFilter,
                        Title = "Disable unnecessary Bloom filter on low-cardinality or write-focused column",
                        TargetColumn = path,
                        Severity = TuningSeverity.Medium,
                        Impact = TuningImpact.Medium,
                        Goal = goal,
                        Rationale = FormattableString.Invariant(
                            $"Column '{path}' has a {col.BloomFilterBytes}-byte Bloom filter, but is low-cardinality dictionary-encoded (or tuned for {goal}). Dictionary and page statistics already prune row groups/pages without Bloom filter overhead."),
                        ObservedEvidence = evidence,
                        SuggestedBuilderCalls = new[]
                        {
                            $"builder.DisableBloomFilter(\"{escapedPath}\");"
                        },
                        WriterBuilderAction = b => b.DisableBloomFilter(path)
                    });
                    continue;
                }
            }

            // Case B: High-cardinality String / UUID / ID column lacks BloomFilter or PageIndex when optimizing for selective reads (or Balanced on explicit ID/UUID columns).
            var isPointLookupCandidateType = col.PhysicalType is PhysicalType.ByteArray or PhysicalType.FixedLenByteArray or PhysicalType.Int64 or PhysicalType.Int32;
            if (!isPointLookupCandidateType)
            {
                continue;
            }

            var isUuidOrKeyColumn = string.Equals(col.LogicalType, "UUID", StringComparison.OrdinalIgnoreCase)
                || IsPointLookupColumnName(col.ColumnName, col.ColumnPath);
            var isHighCardinalityColumn = col.HasDictionaryFallback
                || (col.DictionaryPageCount == 0 && col.PlainDataPageCount > 0)
                || isUuidOrKeyColumn;

            if (!isHighCardinalityColumn)
            {
                continue;
            }

            var shouldRecommendSelectiveIndexes = goal == TuningGoal.FastSelectiveReads
                || (goal == TuningGoal.Balanced && isUuidOrKeyColumn && (col.HasDictionaryFallback || string.Equals(col.LogicalType, "UUID", StringComparison.OrdinalIgnoreCase)));

            if (!shouldRecommendSelectiveIndexes)
            {
                continue;
            }

            var missingBloom = !col.HasBloomFilter;
            var missingPageIndex = !col.HasColumnIndex || !col.HasOffsetIndex;
            if (!missingBloom && !missingPageIndex)
            {
                continue;
            }

            var estimatedNdv = EstimateNdv(col, inspection.NumRows);
            var calls = new List<string>();
            if (missingBloom)
            {
                calls.Add($"builder.EnableBloomFilter(\"{escapedPath}\");");
                calls.Add(FormattableString.Invariant($"builder.BloomFilterNdv(\"{escapedPath}\", {estimatedNdv}UL);"));
            }
            if (missingPageIndex)
            {
                calls.Add("builder.EnableWritePageIndex();");
            }

            var selectiveEvidence = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["columnPath"] = path,
                ["physicalType"] = col.PhysicalType.ToString(),
                ["logicalType"] = col.LogicalType,
                ["hasBloomFilter"] = col.HasBloomFilter,
                ["hasColumnIndex"] = col.HasColumnIndex,
                ["hasOffsetIndex"] = col.HasOffsetIndex,
                ["hasDictionaryFallback"] = col.HasDictionaryFallback,
                ["isUuidOrKeyColumn"] = isUuidOrKeyColumn,
                ["estimatedNdv"] = (long)estimatedNdv
            };

            recommendations.Add(new TuningRecommendation
            {
                Code = RulePointLookupIndexAndBloomFilter,
                Title = "Enable Bloom filter and page index for selective point lookups",
                TargetColumn = path,
                Severity = goal == TuningGoal.FastSelectiveReads ? TuningSeverity.High : TuningSeverity.Medium,
                Impact = TuningImpact.High,
                Goal = goal,
                Rationale = FormattableString.Invariant(
                    $"High-cardinality / key column '{path}' ({col.PhysicalType}, LogicalType={col.LogicalType}) lacks {(missingBloom && missingPageIndex ? "a Split-Block Bloom Filter and Page Index" : missingBloom ? "a Split-Block Bloom Filter" : "a Page Index")}. Enabling Bloom filter (NDV ~{estimatedNdv}) and page indexes allows selective readers to skip non-matching row groups and data pages."),
                ObservedEvidence = selectiveEvidence,
                SuggestedBuilderCalls = calls,
                SuggestedReaderBuilderCalls = new[]
                {
                    "readerProperties.EnableBufferedStream();"
                },
                WriterBuilderAction = b =>
                {
                    if (missingBloom)
                    {
                        b.EnableBloomFilter(path);
                        b.BloomFilterNdv(path, estimatedNdv);
                    }
                    if (missingPageIndex)
                    {
                        b.EnableWritePageIndex();
                    }
                },
                ReaderPropertiesAction = rp => rp.EnableBufferedStream()
            });
        }
    }

    private static void EvaluateRule007CodecMismatch(
        ParquetFileInspectionReport inspection,
        TuningGoal goal,
        List<TuningRecommendation> recommendations)
    {
        foreach (var col in inspection.Columns)
        {
            if (col.TotalUncompressedBytes <= 0)
            {
                continue;
            }

            var path = col.ColumnPath;
            var escapedPath = EscapeCSharpString(path);
            var currentCodec = col.Compression;

            // Condition 1: Uncompressed column with non-trivial size
            var effectiveEncodedBytes = col.TotalUncompressedBytes;
            if (col.UnencodedByteArrayDataBytes is > 0 && col.UnencodedByteArrayDataBytes.Value > effectiveEncodedBytes)
            {
                effectiveEncodedBytes = col.UnencodedByteArrayDataBytes.Value;
            }
            var isUncompressedLargeEnough = currentCodec == Compression.Uncompressed
                && (effectiveEncodedBytes >= MinColumnBytesForCodecRecommendation
                    || col.TotalValues >= 512
                    || (goal == TuningGoal.MinFileSize && effectiveEncodedBytes >= 256));

            // Condition 2: Slow heavy-CPU codec (Gzip or Brotli) used on write-heavy or balanced workloads
            var isSlowLegacyCodec = currentCodec is Compression.Gzip or Compression.Brotli;

            // Condition 3: Fast codec (Snappy/Lz4) used when goal explicitly requests MinFileSize
            var isLightCodecUnderMinFileSize = goal == TuningGoal.MinFileSize
                && currentCodec is Compression.Snappy or Compression.Lz4 or Compression.Lz4Frame
                && col.TotalUncompressedBytes >= MinColumnBytesForCodecRecommendation;

            // Condition 4: Zstd used when goal explicitly requests MaxWriteThroughput
            var isHeavyCodecUnderMaxThroughput = goal == TuningGoal.MaxWriteThroughput
                && currentCodec == Compression.Zstd
                && col.TotalUncompressedBytes >= MinColumnBytesForCodecRecommendation;

            if (!isUncompressedLargeEnough && !isSlowLegacyCodec && !isLightCodecUnderMinFileSize && !isHeavyCodecUnderMaxThroughput)
            {
                continue;
            }

            var recommendedCodec = goal switch
            {
                TuningGoal.MaxWriteThroughput => Compression.Snappy,
                TuningGoal.MinFileSize => Compression.Zstd,
                TuningGoal.Balanced => isUncompressedLargeEnough || isSlowLegacyCodec ? Compression.Zstd : currentCodec,
                TuningGoal.FastSelectiveReads => isSlowLegacyCodec ? Compression.Lz4 : Compression.Zstd,
                TuningGoal.LowMemory => Compression.Snappy,
                _ => Compression.Zstd
            };

            if (recommendedCodec == currentCodec)
            {
                continue;
            }

            var severity = isSlowLegacyCodec || (currentCodec == Compression.Uncompressed && col.TotalUncompressedBytes >= 64 * 1024)
                ? TuningSeverity.High
                : TuningSeverity.Medium;

            var evidence = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["columnPath"] = path,
                ["currentCompression"] = currentCodec.ToString(),
                ["recommendedCompression"] = recommendedCodec.ToString(),
                ["totalUncompressedBytes"] = col.TotalUncompressedBytes,
                ["totalCompressedBytes"] = col.TotalCompressedBytes,
                ["compressionRatio"] = Math.Round(col.CompressionRatio, 4),
                ["fileSizeSharePercent"] = Math.Round(col.FileSizeSharePercent, 2)
            };

            var reason = isSlowLegacyCodec
                ? FormattableString.Invariant($"Column '{path}' uses legacy high-CPU compression ({currentCodec}). Switching to Compression.{recommendedCodec} improves throughput and decompression speed with equal or better compression ratio.")
                : currentCodec == Compression.Uncompressed
                    ? FormattableString.Invariant($"Column '{path}' ({col.TotalUncompressedBytes} bytes) is stored Uncompressed. Switching to Compression.{recommendedCodec} reduces storage footprint and I/O.")
                    : FormattableString.Invariant($"Column '{path}' uses Compression.{currentCodec} ({col.CompressionRatio:F2}x ratio). For goal {goal}, Compression.{recommendedCodec} provides a better trade-off.");

            recommendations.Add(new TuningRecommendation
            {
                Code = RuleCodecSelection,
                Title = $"Switch column compression from {currentCodec} to {recommendedCodec}",
                TargetColumn = path,
                Severity = severity,
                Impact = severity == TuningSeverity.High ? TuningImpact.High : TuningImpact.Medium,
                Goal = goal,
                Rationale = reason,
                ObservedEvidence = evidence,
                SuggestedBuilderCalls = new[]
                {
                    $"builder.Compression(\"{escapedPath}\", Compression.{recommendedCodec});"
                },
                WriterBuilderAction = b => b.Compression(path, recommendedCodec)
            });
        }
    }

    private static void SupplementFromArrowSample(
        RecordBatch sampleBatch,
        ParquetFileInspectionReport inspection,
        TuningGoal goal,
        List<TuningRecommendation> recommendations)
    {
        if (sampleBatch.Length <= 0)
        {
            return;
        }

        // Check each top-level Arrow column for high-cardinality strings/binaries where sample batch was too small
        // to trigger a dictionary page limit fallback in the temporary file, or monotonic integer columns.
        var fieldList = sampleBatch.Schema.FieldsList;
        var count = Math.Min(fieldList.Count, sampleBatch.ColumnCount);

        for (var i = 0; i < count; ++i)
        {
            var field = fieldList[i];
            var array = sampleBatch.Column(i);
            var colPath = field.Name;
            var escapedPath = EscapeCSharpString(colPath);

            // High-cardinality StringArray / BinaryArray in sample -> PSR_TUNE_001 if not already emitted for this column
            if (array is StringArray stringArray && array.Length >= 16)
            {
                var alreadyHas001 = recommendations.Any(r =>
                    r.Code == RuleUnproductiveDictionary &&
                    string.Equals(r.TargetColumn, colPath, StringComparison.Ordinal));

                if (!alreadyHas001)
                {
                    var distinct = new HashSet<string>(StringComparer.Ordinal);
                    var nonNullCount = 0;
                    var sampleLimit = Math.Min(stringArray.Length, 4096);
                    for (var row = 0; row < sampleLimit; ++row)
                    {
                        if (stringArray.IsNull(row)) continue;
                        ++nonNullCount;
                        distinct.Add(stringArray.GetString(row));
                    }

                    var distinctRatio = nonNullCount > 0 ? (double)distinct.Count / nonNullCount : 0.0;
                    if (nonNullCount >= 16 && distinctRatio >= 0.80)
                    {
                        var evidence = new Dictionary<string, object?>(StringComparer.Ordinal)
                        {
                            ["columnPath"] = colPath,
                            ["sampleRowCount"] = sampleLimit,
                            ["nonNullCount"] = nonNullCount,
                            ["distinctValueCount"] = distinct.Count,
                            ["distinctCardinalityRatio"] = Math.Round(distinctRatio, 4)
                        };

                        recommendations.Add(new TuningRecommendation
                        {
                            Code = RuleUnproductiveDictionary,
                            Title = "Disable unproductive dictionary encoding on high-cardinality sample column",
                            TargetColumn = colPath,
                            Severity = distinctRatio >= 0.95 ? TuningSeverity.High : TuningSeverity.Medium,
                            Impact = TuningImpact.High,
                            Goal = goal,
                            Rationale = FormattableString.Invariant(
                                $"Sample column '{colPath}' has {distinct.Count} distinct values across {nonNullCount} non-null rows ({distinctRatio:P1} unique). Disabling dictionary avoids dictionary hash-table construction and fallback overhead."),
                            ObservedEvidence = evidence,
                            SuggestedBuilderCalls = new[]
                            {
                                $"builder.DisableDictionary(\"{escapedPath}\");"
                            },
                            WriterBuilderAction = b => b.DisableDictionary(colPath)
                        });

                        // Also check PSR_TUNE_006 for FastSelectiveReads on high-cardinality sample string column
                        var alreadyHas006 = recommendations.Any(r =>
                            r.Code == RulePointLookupIndexAndBloomFilter &&
                            string.Equals(r.TargetColumn, colPath, StringComparison.Ordinal));
                        if (!alreadyHas006 && goal == TuningGoal.FastSelectiveReads)
                        {
                            var estimatedNdv = (ulong)Math.Max(16, distinct.Count);
                            recommendations.Add(new TuningRecommendation
                            {
                                Code = RulePointLookupIndexAndBloomFilter,
                                Title = "Enable Bloom filter and page index for selective point lookups",
                                TargetColumn = colPath,
                                Severity = TuningSeverity.High,
                                Impact = TuningImpact.High,
                                Goal = goal,
                                Rationale = FormattableString.Invariant(
                                    $"High-cardinality sample column '{colPath}' ({distinctRatio:P1} unique) benefits from a Split-Block Bloom Filter and Page Index for selective reads."),
                                ObservedEvidence = new Dictionary<string, object?>(StringComparer.Ordinal)
                                {
                                    ["columnPath"] = colPath,
                                    ["distinctCardinalityRatio"] = Math.Round(distinctRatio, 4),
                                    ["estimatedNdv"] = (long)estimatedNdv
                                },
                                SuggestedBuilderCalls = new[]
                                {
                                    $"builder.EnableBloomFilter(\"{escapedPath}\");",
                                    FormattableString.Invariant($"builder.BloomFilterNdv(\"{escapedPath}\", {estimatedNdv}UL);"),
                                    "builder.EnableWritePageIndex();"
                                },
                                SuggestedReaderBuilderCalls = new[]
                                {
                                    "readerProperties.EnableBufferedStream();"
                                },
                                WriterBuilderAction = b =>
                                {
                                    b.EnableBloomFilter(colPath);
                                    b.BloomFilterNdv(colPath, estimatedNdv);
                                    b.EnableWritePageIndex();
                                },
                                ReaderPropertiesAction = rp => rp.EnableBufferedStream()
                            });
                        }
                    }
                }
            }
        }
    }

    private static bool TryParseDecimalLogicalType(string logicalTypeText, out int precision, out int scale)
    {
        precision = 0;
        scale = 0;
        if (string.IsNullOrEmpty(logicalTypeText) || !logicalTypeText.StartsWith("Decimal(", StringComparison.Ordinal))
        {
            return false;
        }

        // Format from LogicalType.ToString(): "Decimal(precision=10, scale=2)"
        const string precisionPrefix = "precision=";
        const string scalePrefix = "scale=";

        var pIdx = logicalTypeText.IndexOf(precisionPrefix, StringComparison.Ordinal);
        if (pIdx < 0) return false;
        pIdx += precisionPrefix.Length;
        var pEnd = logicalTypeText.IndexOfAny(new[] { ',', ')' }, pIdx);
        if (pEnd < 0) return false;

        if (!int.TryParse(
            logicalTypeText.AsSpan(pIdx, pEnd - pIdx),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out precision))
        {
            return false;
        }

        var sIdx = logicalTypeText.IndexOf(scalePrefix, StringComparison.Ordinal);
        if (sIdx >= 0)
        {
            sIdx += scalePrefix.Length;
            var sEnd = logicalTypeText.IndexOfAny(new[] { ',', ')' }, sIdx);
            if (sEnd > sIdx)
            {
                _ = int.TryParse(
                    logicalTypeText.AsSpan(sIdx, sEnd - sIdx),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out scale);
            }
        }

        return true;
    }

    private static bool IsTemporalOrMonotonicColumnName(string columnName, string columnPath)
    {
        var candidate = string.IsNullOrEmpty(columnName) ? columnPath : columnName;
        if (string.IsNullOrEmpty(candidate)) return false;

        return candidate.EndsWith("_id", StringComparison.OrdinalIgnoreCase)
            || candidate.EndsWith("Id", StringComparison.Ordinal)
            || string.Equals(candidate, "id", StringComparison.OrdinalIgnoreCase)
            || candidate.Contains("timestamp", StringComparison.OrdinalIgnoreCase)
            || candidate.EndsWith("_ts", StringComparison.OrdinalIgnoreCase)
            || candidate.EndsWith("_time", StringComparison.OrdinalIgnoreCase)
            || candidate.Contains("seq", StringComparison.OrdinalIgnoreCase)
            || candidate.Contains("offset", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPointLookupColumnName(string columnName, string columnPath)
    {
        var candidate = string.IsNullOrEmpty(columnName) ? columnPath : columnName;
        if (string.IsNullOrEmpty(candidate)) return false;

        return candidate.EndsWith("_id", StringComparison.OrdinalIgnoreCase)
            || candidate.EndsWith("Id", StringComparison.Ordinal)
            || string.Equals(candidate, "id", StringComparison.OrdinalIgnoreCase)
            || candidate.Contains("uuid", StringComparison.OrdinalIgnoreCase)
            || candidate.Contains("guid", StringComparison.OrdinalIgnoreCase)
            || candidate.EndsWith("_key", StringComparison.OrdinalIgnoreCase)
            || candidate.EndsWith("Key", StringComparison.Ordinal)
            || candidate.Contains("trace", StringComparison.OrdinalIgnoreCase)
            || candidate.Contains("token", StringComparison.OrdinalIgnoreCase);
    }

    private static ulong EstimateNdv(ColumnInspectionSummary col, long numRows)
    {
        if (col.DistinctCount is > 0)
        {
            return (ulong)col.DistinctCount.Value;
        }
        if (col.TotalValues > 0)
        {
            return (ulong)Math.Max(16L, Math.Min(col.TotalValues, 10_000_000L));
        }
        return (ulong)Math.Max(16L, Math.Min(numRows, 10_000_000L));
    }

    private static long ClampRowGroupLength(long rawRows)
    {
        if (rawRows <= 4_096) return 4_096;
        if (rawRows >= 16_777_216) return 16_777_216;

        // Round to a clean power-of-two or human-friendly multiple
        long power = 4_096;
        while (power < rawRows && power < 16_777_216)
        {
            power <<= 1;
        }
        return power;
    }

    private static long CalculateRecommendedWriteBatchSize(
        double avgBytesPerRow,
        int numColumns,
        TuningGoal goal,
        long maxRowGroupLength)
    {
        long baseBatchSize;
        if (goal == TuningGoal.LowMemory || numColumns >= 64 || avgBytesPerRow >= 1024.0)
        {
            baseBatchSize = 4_096;
        }
        else if (goal == TuningGoal.MaxWriteThroughput && avgBytesPerRow <= 128.0 && numColumns <= 16)
        {
            baseBatchSize = 65_536;
        }
        else
        {
            baseBatchSize = 16_384;
        }

        return Math.Max(1_024, Math.Min(baseBatchSize, maxRowGroupLength));
    }

    private static string EscapeCSharpString(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
             .Replace("\"", "\\\"", StringComparison.Ordinal);
}
