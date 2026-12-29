using System;
using System.Threading;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ParquetSharpRust;

public sealed class ParquetInspectionOptions
{
    public static ParquetInspectionOptions Default { get; } = new();

    public bool IncludeColumnStatisticsValues { get; init; } = false;
    public bool IncludeKeyValueMetadata { get; init; } = false;
    public bool IncludePageIndexSummary { get; init; } = true;
}

public sealed class RowGroupDistributionSummary
{
    public long MinRows { get; init; }
    public double MedianRows { get; init; }
    public long MaxRows { get; init; }
    public long MinUncompressedBytes { get; init; }
    public double MedianUncompressedBytes { get; init; }
    public long MaxUncompressedBytes { get; init; }
    public long MinCompressedBytes { get; init; }
    public double MedianCompressedBytes { get; init; }
    public long MaxCompressedBytes { get; init; }
    public double RowCountSkewRatio { get; init; }
    public double ByteSizeSkewRatio { get; init; }
    public int TooSmallRowGroupCount { get; init; }
    public int TooLargeRowGroupCount { get; init; }
    public bool HasTrailingTinyRowGroup { get; init; }
    public bool AreRowGroupsConsistentlyUndersized { get; init; }
}

public sealed class RowGroupSummary
{
    public int RowGroupIndex { get; init; }
    public short? Ordinal { get; init; }
    public long NumRows { get; init; }
    public long TotalUncompressedBytes { get; init; }
    public long TotalCompressedBytes { get; init; }
    public double CompressionRatio { get; init; }
    public long? FileOffset { get; init; }
    public bool IsTooSmall { get; init; }
    public bool IsTooLarge { get; init; }
    public bool IsTrailingTinyRowGroup { get; init; }
}

public sealed class ColumnStatisticsSummary
{
    public bool HasMinMax { get; init; }
    public string? MinValue { get; init; }
    public string? MaxValue { get; init; }
    public long? NullCount { get; init; }
    public long? DistinctCount { get; init; }
    public long? NanCount { get; init; }
    public bool IsMinValueExact { get; init; }
    public bool IsMaxValueExact { get; init; }
}

public sealed class PageIndexInspectionSummary
{
    public bool HasColumnIndex { get; init; }
    public long ColumnIndexBytes { get; init; }
    public bool HasOffsetIndex { get; init; }
    public long OffsetIndexBytes { get; init; }
    public long TotalPageIndexBytes { get; init; }
    public int IndexedPageCount { get; init; }
    public int NullPageCount { get; init; }
    public BoundaryOrder? BoundaryOrder { get; init; }
}

public sealed class ColumnInspectionSummary
{
    public int ColumnIndex { get; init; }
    public string ColumnName { get; init; } = string.Empty;
    public string ColumnPath { get; init; } = string.Empty;
    public PhysicalType PhysicalType { get; init; }
    public string LogicalType { get; init; } = string.Empty;
    public Compression Compression { get; init; }
    public long TotalCompressedBytes { get; init; }
    public long TotalUncompressedBytes { get; init; }
    public double FileSizeSharePercent { get; init; }
    public double CompressionRatio { get; init; }
    public long TotalValues { get; init; }
    public double AverageBytesPerValue { get; init; }
    public double AverageUncompressedBytesPerValue { get; init; }
    public IReadOnlyList<Encoding> Encodings { get; init; } = Array.Empty<Encoding>();
    public int DictionaryPageCount { get; init; }
    public int DictionaryDataPageCount { get; init; }
    public int PlainDataPageCount { get; init; }
    public int FallbackPlainDataPageCount { get; init; }
    public double DictionaryFallbackRatio { get; init; }
    public bool HasDictionaryFallback { get; init; }
    public bool HasStatistics { get; init; }
    public long StatisticsBytes { get; init; }
    public bool StatisticsValuesRedacted { get; init; }
    public ColumnStatisticsSummary? Statistics { get; init; }
    public string? MinValue { get; init; }
    public string? MaxValue { get; init; }
    public long? NullCount { get; init; }
    public long? DistinctCount { get; init; }
    public long? NanCount { get; init; }
    public bool HasSizeStatistics { get; init; }
    public long SizeStatisticsBytes { get; init; }
    public long? UnencodedByteArrayDataBytes { get; init; }
    public long RepetitionLevelHistogramBytes { get; init; }
    public long DefinitionLevelHistogramBytes { get; init; }
    public bool HasColumnIndex { get; init; }
    public long ColumnIndexBytes { get; init; }
    public bool HasOffsetIndex { get; init; }
    public long OffsetIndexBytes { get; init; }
    public PageIndexInspectionSummary? PageIndexSummary { get; init; }
    public bool HasBloomFilter { get; init; }
    public long BloomFilterBytes { get; init; }
}

public sealed class ParquetFileInspectionReport
{
    public string SchemaVersion { get; init; } = ParquetInspector.CurrentSchemaVersion;
    public ParquetVersion ParquetVersion { get; init; }
    public string CreatedBy { get; init; } = string.Empty;
    public string SchemaName { get; init; } = string.Empty;
    public long NumRows { get; init; }
    public int NumRowGroups { get; init; }
    public int NumColumns { get; init; }
    public int NumSchemaElements { get; init; }
    public int FooterMetadataBytes { get; init; }
    public long TotalUncompressedBytes { get; init; }
    public long TotalCompressedBytes { get; init; }
    public double OverallCompressionRatio { get; init; }
    public int KeyValueMetadataCount { get; init; }
    public bool KeyValueMetadataRedacted { get; init; }
    public IReadOnlyDictionary<string, string>? KeyValueMetadata { get; init; }
    public long MinRows { get; init; }
    public double MedianRows { get; init; }
    public long MaxRows { get; init; }
    public long MinUncompressedBytes { get; init; }
    public double MedianUncompressedBytes { get; init; }
    public long MaxUncompressedBytes { get; init; }
    public long MinCompressedBytes { get; init; }
    public double MedianCompressedBytes { get; init; }
    public long MaxCompressedBytes { get; init; }
    public double RowCountSkewRatio { get; init; }
    public double ByteSizeSkewRatio { get; init; }
    public int TooSmallRowGroupCount { get; init; }
    public int TooLargeRowGroupCount { get; init; }
    public bool HasTrailingTinyRowGroup { get; init; }
    public bool AreRowGroupsConsistentlyUndersized { get; init; }
    public RowGroupDistributionSummary RowGroupDistribution { get; init; } = new();
    public IReadOnlyList<RowGroupSummary> RowGroups { get; init; } = Array.Empty<RowGroupSummary>();
    public IReadOnlyList<ColumnInspectionSummary> Columns { get; init; } = Array.Empty<ColumnInspectionSummary>();

    public string ToJson(bool indented = true) =>
        JsonSerializer.Serialize(
            this,
            indented
                ? ParquetJsonSerializerContext.Indented.ParquetFileInspectionReport
                : ParquetJsonSerializerContext.Compact.ParquetFileInspectionReport);
}

public static class ParquetInspector
{
    public const string CurrentSchemaVersion = "1.0";
    public const long MinRecommendedRowGroupUncompressedBytes = 16L * 1024 * 1024;
    public const long MaxRecommendedRowGroupUncompressedBytes = 512L * 1024 * 1024;

    public static ParquetFileInspectionReport Inspect(string filePath, ParquetInspectionOptions? options = null)
        => Inspect(filePath, options, CancellationToken.None);

    public static ParquetFileInspectionReport Inspect(string filePath, ParquetInspectionOptions? options, CancellationToken cancellationToken)
    {
        if (filePath == null) throw new ArgumentNullException(nameof(filePath));
        using var reader = new ParquetFileReader(filePath, cancellationToken);
        return Inspect(reader, options, cancellationToken);
    }

    public static ParquetFileInspectionReport Inspect(
        string filePath,
        ReaderProperties readerProperties,
        ParquetInspectionOptions? options = null)
        => Inspect(filePath, readerProperties, options, CancellationToken.None);

    public static ParquetFileInspectionReport Inspect(
        string filePath,
        ReaderProperties readerProperties,
        ParquetInspectionOptions? options,
        CancellationToken cancellationToken)
    {
        if (filePath == null) throw new ArgumentNullException(nameof(filePath));
        if (readerProperties == null) throw new ArgumentNullException(nameof(readerProperties));
        using var reader = new ParquetFileReader(filePath, readerProperties, cancellationToken);
        return Inspect(reader, options, cancellationToken);
    }

    public static ParquetFileInspectionReport Inspect(
        Stream stream,
        ParquetInspectionOptions? options = null,
        bool leaveOpen = true)
        => Inspect(stream, options, leaveOpen, CancellationToken.None);

    public static ParquetFileInspectionReport Inspect(
        Stream stream,
        ParquetInspectionOptions? options,
        bool leaveOpen,
        CancellationToken cancellationToken)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        using var reader = new ParquetFileReader(stream, leaveOpen, cancellationToken);
        return Inspect(reader, options, cancellationToken);
    }

    public static ParquetFileInspectionReport Inspect(
        Stream stream,
        ReaderProperties readerProperties,
        ParquetInspectionOptions? options = null,
        bool leaveOpen = true)
        => Inspect(stream, readerProperties, options, leaveOpen, CancellationToken.None);

    public static ParquetFileInspectionReport Inspect(
        Stream stream,
        ReaderProperties readerProperties,
        ParquetInspectionOptions? options,
        bool leaveOpen,
        CancellationToken cancellationToken)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        if (readerProperties == null) throw new ArgumentNullException(nameof(readerProperties));
        using var reader = new ParquetFileReader(stream, readerProperties, leaveOpen, cancellationToken);
        return Inspect(reader, options, cancellationToken);
    }

    public static ParquetFileInspectionReport Inspect(
        ParquetFileReader reader,
        ParquetInspectionOptions? options = null)
        => Inspect(reader, options, CancellationToken.None);

    public static ParquetFileInspectionReport Inspect(
        ParquetFileReader reader,
        ParquetInspectionOptions? options,
        CancellationToken cancellationToken)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));
        using var metaData = reader.FileMetaData;
        return Inspect(metaData, options, cancellationToken);
    }

    public static ParquetFileInspectionReport Inspect(
        FileMetaData metaData,
        ParquetInspectionOptions? options = null)
        => Inspect(metaData, options, CancellationToken.None);

    public static ParquetFileInspectionReport Inspect(
        FileMetaData metaData,
        ParquetInspectionOptions? options,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (metaData == null) throw new ArgumentNullException(nameof(metaData));
        var effectiveOptions = options ?? ParquetInspectionOptions.Default;

        var schema = metaData.Schema;
        var numRowGroups = metaData.NumRowGroups;
        var numColumns = metaData.NumColumns;

        var rawRowGroups = new RowGroupMetaData[numRowGroups];
        for (var rgIndex = 0; rgIndex < numRowGroups; ++rgIndex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            rawRowGroups[rgIndex] = metaData.RowGroup(rgIndex);
        }

        long totalUncompressedBytes = 0;
        long totalCompressedBytes = 0;
        var rowCounts = new long[numRowGroups];
        var uncompressedSizes = new long[numRowGroups];
        var compressedSizes = new long[numRowGroups];

        for (var rgIndex = 0; rgIndex < numRowGroups; ++rgIndex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rg = rawRowGroups[rgIndex];
            var rgUncompressed = rg.TotalByteSize;
            var rgCompressed = rg.TotalCompressedSize;

            // Fall back to summing column chunk sizes if row-group-level totals are zero while chunks are non-empty.
            if (rgUncompressed == 0 && rgCompressed == 0 && numColumns > 0)
            {
                for (var colIndex = 0; colIndex < numColumns; ++colIndex)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var chunk = rg.GetColumnChunkMetaData(colIndex);
                    rgUncompressed += chunk.TotalUncompressedSize;
                    rgCompressed += chunk.TotalCompressedSize;
                }
            }

            rowCounts[rgIndex] = rg.NumRows;
            uncompressedSizes[rgIndex] = rgUncompressed;
            compressedSizes[rgIndex] = rgCompressed;
            totalUncompressedBytes += rgUncompressed;
            totalCompressedBytes += rgCompressed;
        }

        var hasTrailingTinyRowGroup = DetectTrailingTinyRowGroup(rowCounts, uncompressedSizes);

        var rowGroupSummaries = new RowGroupSummary[numRowGroups];
        var tooSmallCount = 0;
        var tooLargeCount = 0;
        for (var rgIndex = 0; rgIndex < numRowGroups; ++rgIndex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rg = rawRowGroups[rgIndex];
            var rgUncompressed = uncompressedSizes[rgIndex];
            var rgCompressed = compressedSizes[rgIndex];
            var isTooSmall = rgUncompressed < MinRecommendedRowGroupUncompressedBytes;
            var isTooLarge = rgUncompressed > MaxRecommendedRowGroupUncompressedBytes;
            if (isTooSmall) ++tooSmallCount;
            if (isTooLarge) ++tooLargeCount;

            rowGroupSummaries[rgIndex] = new RowGroupSummary
            {
                RowGroupIndex = rgIndex,
                Ordinal = rg.Ordinal,
                NumRows = rowCounts[rgIndex],
                TotalUncompressedBytes = rgUncompressed,
                TotalCompressedBytes = rgCompressed,
                CompressionRatio = ComputeRatio(rgUncompressed, rgCompressed),
                FileOffset = rg.FileOffset,
                IsTooSmall = isTooSmall,
                IsTooLarge = isTooLarge,
                IsTrailingTinyRowGroup = hasTrailingTinyRowGroup && rgIndex == numRowGroups - 1
            };
        }

        var sortedRowCounts = (long[])rowCounts.Clone();
        var sortedUncompressed = (long[])uncompressedSizes.Clone();
        var sortedCompressed = (long[])compressedSizes.Clone();
        Array.Sort(sortedRowCounts);
        Array.Sort(sortedUncompressed);
        Array.Sort(sortedCompressed);

        var minRows = numRowGroups > 0 ? sortedRowCounts[0] : 0L;
        var medianRows = ComputeMedian(sortedRowCounts);
        var maxRows = numRowGroups > 0 ? sortedRowCounts[^1] : 0L;

        var minUncompressed = numRowGroups > 0 ? sortedUncompressed[0] : 0L;
        var medianUncompressed = ComputeMedian(sortedUncompressed);
        var maxUncompressed = numRowGroups > 0 ? sortedUncompressed[^1] : 0L;

        var minCompressed = numRowGroups > 0 ? sortedCompressed[0] : 0L;
        var medianCompressed = ComputeMedian(sortedCompressed);
        var maxCompressed = numRowGroups > 0 ? sortedCompressed[^1] : 0L;

        var rowCountSkewRatio = ComputeSkewRatio(minRows, maxRows);
        var byteSizeSkewRatio = ComputeSkewRatio(minUncompressed, maxUncompressed);
        var areConsistentlyUndersized = numRowGroups > 0
            && tooSmallCount == numRowGroups
            && !hasTrailingTinyRowGroup;

        var distribution = new RowGroupDistributionSummary
        {
            MinRows = minRows,
            MedianRows = medianRows,
            MaxRows = maxRows,
            MinUncompressedBytes = minUncompressed,
            MedianUncompressedBytes = medianUncompressed,
            MaxUncompressedBytes = maxUncompressed,
            MinCompressedBytes = minCompressed,
            MedianCompressedBytes = medianCompressed,
            MaxCompressedBytes = maxCompressed,
            RowCountSkewRatio = rowCountSkewRatio,
            ByteSizeSkewRatio = byteSizeSkewRatio,
            TooSmallRowGroupCount = tooSmallCount,
            TooLargeRowGroupCount = tooLargeCount,
            HasTrailingTinyRowGroup = hasTrailingTinyRowGroup,
            AreRowGroupsConsistentlyUndersized = areConsistentlyUndersized
        };

        var columnSummaries = new ColumnInspectionSummary[numColumns];
        for (var colIndex = 0; colIndex < numColumns; ++colIndex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            columnSummaries[colIndex] = BuildColumnSummary(
                colIndex,
                schema.Column(colIndex),
                rawRowGroups,
                totalCompressedBytes,
                effectiveOptions,
                cancellationToken);
        }

        var kvMeta = metaData.KeyValueMetadata;
        var kvCount = kvMeta.Count;
        IReadOnlyDictionary<string, string>? exposedKvMeta = null;
        if (effectiveOptions.IncludeKeyValueMetadata)
        {
            var sortedKv = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in kvMeta)
            {
                sortedKv[pair.Key] = pair.Value;
            }
            exposedKvMeta = sortedKv;
        }

        return new ParquetFileInspectionReport
        {
            SchemaVersion = CurrentSchemaVersion,
            ParquetVersion = metaData.Version,
            CreatedBy = metaData.CreatedBy,
            SchemaName = schema.Name,
            NumRows = metaData.NumRows,
            NumRowGroups = numRowGroups,
            NumColumns = numColumns,
            NumSchemaElements = metaData.NumSchemaElements,
            FooterMetadataBytes = metaData.Size,
            TotalUncompressedBytes = totalUncompressedBytes,
            TotalCompressedBytes = totalCompressedBytes,
            OverallCompressionRatio = ComputeRatio(totalUncompressedBytes, totalCompressedBytes),
            KeyValueMetadataCount = kvCount,
            KeyValueMetadataRedacted = !effectiveOptions.IncludeKeyValueMetadata && kvCount > 0,
            KeyValueMetadata = exposedKvMeta,
            MinRows = minRows,
            MedianRows = medianRows,
            MaxRows = maxRows,
            MinUncompressedBytes = minUncompressed,
            MedianUncompressedBytes = medianUncompressed,
            MaxUncompressedBytes = maxUncompressed,
            MinCompressedBytes = minCompressed,
            MedianCompressedBytes = medianCompressed,
            MaxCompressedBytes = maxCompressed,
            RowCountSkewRatio = rowCountSkewRatio,
            ByteSizeSkewRatio = byteSizeSkewRatio,
            TooSmallRowGroupCount = tooSmallCount,
            TooLargeRowGroupCount = tooLargeCount,
            HasTrailingTinyRowGroup = hasTrailingTinyRowGroup,
            AreRowGroupsConsistentlyUndersized = areConsistentlyUndersized,
            RowGroupDistribution = distribution,
            RowGroups = rowGroupSummaries,
            Columns = columnSummaries
        };
    }

    private static ColumnInspectionSummary BuildColumnSummary(
        int columnIndex,
        ColumnDescriptor descriptor,
        RowGroupMetaData[] rowGroups,
        long fileTotalCompressedBytes,
        ParquetInspectionOptions options,
        CancellationToken cancellationToken)
    {
        using var columnPath = descriptor.Path;
        var dotPath = columnPath.ToDotString();
        var physicalType = descriptor.PhysicalType;
        var logicalTypeText = descriptor.LogicalType.ToString();

        var compression = Compression.Uncompressed;
        long colCompressedBytes = 0;
        long colUncompressedBytes = 0;
        long totalValues = 0;
        var encodingsSet = new SortedSet<Encoding>();

        var dictPageCount = 0;
        var dictDataPageCount = 0;
        var plainDataPageCount = 0;
        var hasDictOffsetInAnyChunk = false;

        var hasStatistics = false;
        long statisticsBytes = 0;
        var hasMinMax = false;
        object? aggregatedMin = null;
        object? aggregatedMax = null;
        var isMinExact = true;
        var isMaxExact = true;
        var hasNullCount = false;
        long aggregatedNullCount = 0;
        var hasDistinctCount = false;
        long aggregatedDistinctCount = 0;
        var hasNanCount = false;
        long aggregatedNanCount = 0;

        var hasSizeStatistics = false;
        long sizeStatisticsBytes = 0;
        var hasUnencodedByteArrayBytes = false;
        long unencodedByteArrayBytes = 0;
        long repHistBytes = 0;
        long defHistBytes = 0;

        var hasColumnIndex = false;
        long columnIndexBytes = 0;
        var hasOffsetIndex = false;
        long offsetIndexBytes = 0;
        var indexedPageCount = 0;
        var nullPageCount = 0;
        BoundaryOrder? boundaryOrder = null;

        var hasBloomFilter = false;
        long bloomFilterBytes = 0;

        for (var rgIndex = 0; rgIndex < rowGroups.Length; ++rgIndex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var chunk = rowGroups[rgIndex].GetColumnChunkMetaData(columnIndex);
            if (rgIndex == 0)
            {
                compression = chunk.Compression;
            }

            colCompressedBytes += chunk.TotalCompressedSize;
            colUncompressedBytes += chunk.TotalUncompressedSize;
            totalValues += chunk.NumValues;

            foreach (var enc in chunk.Encodings)
            {
                encodingsSet.Add(enc);
            }

            if (chunk.DictionaryPageOffset.HasValue)
            {
                hasDictOffsetInAnyChunk = true;
            }

            foreach (var stat in chunk.EncodingStats)
            {
                encodingsSet.Add(stat.Encoding);
                if (stat.PageType == PageType.DictionaryPage)
                {
                    dictPageCount += stat.Count;
                }
                else if (stat.PageType is PageType.DataPage or PageType.DataPageV2)
                {
                    if (stat.Encoding is Encoding.RleDictionary or Encoding.PlainDictionary)
                    {
                        dictDataPageCount += stat.Count;
                    }
                    else if (stat.Encoding == Encoding.Plain)
                    {
                        plainDataPageCount += stat.Count;
                    }
                }
            }

            if (chunk.IsStatsSet)
            {
                using var stats = chunk.Statistics;
                if (stats != null)
                {
                    hasStatistics = true;
                    statisticsBytes += stats.GetEstimatedMetadataBytes();

                    if (options.IncludeColumnStatisticsValues)
                    {
                        if (stats.NullCount >= 0)
                        {
                            hasNullCount = true;
                            aggregatedNullCount += stats.NullCount;
                        }
                        if (stats.DistinctCount >= 0)
                        {
                            hasDistinctCount = true;
                            aggregatedDistinctCount += stats.DistinctCount;
                        }
                        if (stats.HasNanCount && stats.NanCount.HasValue)
                        {
                            hasNanCount = true;
                            aggregatedNanCount += stats.NanCount.Value;
                        }
                        if (stats.HasMinMax)
                        {
                            var chunkMin = stats.MinUntyped;
                            var chunkMax = stats.MaxUntyped;
                            if (!hasMinMax)
                            {
                                hasMinMax = true;
                                aggregatedMin = chunkMin;
                                aggregatedMax = chunkMax;
                                isMinExact = stats.IsMinValueExact;
                                isMaxExact = stats.IsMaxValueExact;
                            }
                            else
                            {
                                if (CompareStatValues(physicalType, descriptor.LogicalType, chunkMin, aggregatedMin!) < 0)
                                {
                                    aggregatedMin = chunkMin;
                                }
                                if (CompareStatValues(physicalType, descriptor.LogicalType, chunkMax, aggregatedMax!) > 0)
                                {
                                    aggregatedMax = chunkMax;
                                }
                                isMinExact &= stats.IsMinValueExact;
                                isMaxExact &= stats.IsMaxValueExact;
                            }
                        }
                    }
                }
            }

            var sizeStats = chunk.SizeStatistics;
            if (sizeStats is { IsValid: true })
            {
                hasSizeStatistics = true;
                if (sizeStats.UnencodedByteArrayDataBytes.HasValue)
                {
                    hasUnencodedByteArrayBytes = true;
                    unencodedByteArrayBytes += sizeStats.UnencodedByteArrayDataBytes.Value;
                    sizeStatisticsBytes += sizeof(long);
                }
                var chunkRepBytes = (long)sizeStats.RepetitionLevelHistogram.Length * sizeof(long);
                var chunkDefBytes = (long)sizeStats.DefinitionLevelHistogram.Length * sizeof(long);
                repHistBytes += chunkRepBytes;
                defHistBytes += chunkDefBytes;
                sizeStatisticsBytes += chunkRepBytes + chunkDefBytes;
            }

            if (options.IncludePageIndexSummary)
            {
                using var colIdx = chunk.ColumnIndex;
                if (colIdx != null || chunk.ColumnIndexLength is > 0 || chunk.ColumnIndexOffset.HasValue)
                {
                    hasColumnIndex = true;
                    columnIndexBytes += chunk.ColumnIndexLength ?? 0;
                    if (colIdx != null)
                    {
                        foreach (var isNull in colIdx.NullPages)
                        {
                            if (isNull) ++nullPageCount;
                        }
                        if (boundaryOrder == null)
                        {
                            boundaryOrder = colIdx.BoundaryOrder;
                        }
                        else if (boundaryOrder.Value != colIdx.BoundaryOrder)
                        {
                            boundaryOrder = BoundaryOrder.Unordered;
                        }
                    }
                }

                using var offIdx = chunk.OffsetIndex;
                if (offIdx != null || chunk.OffsetIndexLength is > 0 || chunk.OffsetIndexOffset.HasValue)
                {
                    hasOffsetIndex = true;
                    offsetIndexBytes += chunk.OffsetIndexLength ?? 0;
                    if (offIdx != null)
                    {
                        indexedPageCount += offIdx.NumPages;
                    }
                    else if (colIdx != null)
                    {
                        indexedPageCount += colIdx.NumPages;
                    }
                }
                else if (colIdx != null)
                {
                    indexedPageCount += colIdx.NumPages;
                }
            }

            if (chunk.BloomFilterOffset.HasValue || chunk.BloomFilterLength is > 0)
            {
                hasBloomFilter = true;
                bloomFilterBytes += chunk.BloomFilterLength ?? 0;
            }
        }

        var dictionaryUsed = dictPageCount > 0 || dictDataPageCount > 0 || hasDictOffsetInAnyChunk;
        var fallbackPlainCount = dictionaryUsed ? plainDataPageCount : 0;
        var totalCandidateDataPages = dictDataPageCount + fallbackPlainCount;
        var dictFallbackRatio = dictionaryUsed && totalCandidateDataPages > 0
            ? (double)fallbackPlainCount / totalCandidateDataPages
            : 0.0;

        string? formattedMin = null;
        string? formattedMax = null;
        ColumnStatisticsSummary? statisticsSummary = null;
        long? exposedNullCount = null;
        long? exposedDistinctCount = null;
        long? exposedNanCount = null;

        if (hasStatistics && options.IncludeColumnStatisticsValues)
        {
            if (hasMinMax)
            {
                formattedMin = FormatStatValue(physicalType, descriptor.LogicalType, aggregatedMin!);
                formattedMax = FormatStatValue(physicalType, descriptor.LogicalType, aggregatedMax!);
            }
            exposedNullCount = hasNullCount ? aggregatedNullCount : null;
            exposedDistinctCount = hasDistinctCount ? aggregatedDistinctCount : null;
            exposedNanCount = hasNanCount ? aggregatedNanCount : null;

            statisticsSummary = new ColumnStatisticsSummary
            {
                HasMinMax = hasMinMax,
                MinValue = formattedMin,
                MaxValue = formattedMax,
                NullCount = exposedNullCount,
                DistinctCount = exposedDistinctCount,
                NanCount = exposedNanCount,
                IsMinValueExact = hasMinMax && isMinExact,
                IsMaxValueExact = hasMinMax && isMaxExact
            };
        }

        PageIndexInspectionSummary? pageIndexSummary = null;
        if (options.IncludePageIndexSummary)
        {
            pageIndexSummary = new PageIndexInspectionSummary
            {
                HasColumnIndex = hasColumnIndex,
                ColumnIndexBytes = columnIndexBytes,
                HasOffsetIndex = hasOffsetIndex,
                OffsetIndexBytes = offsetIndexBytes,
                TotalPageIndexBytes = columnIndexBytes + offsetIndexBytes,
                IndexedPageCount = indexedPageCount,
                NullPageCount = nullPageCount,
                BoundaryOrder = boundaryOrder
            };
        }

        return new ColumnInspectionSummary
        {
            ColumnIndex = columnIndex,
            ColumnName = descriptor.Name,
            ColumnPath = dotPath,
            PhysicalType = physicalType,
            LogicalType = logicalTypeText,
            Compression = compression,
            TotalCompressedBytes = colCompressedBytes,
            TotalUncompressedBytes = colUncompressedBytes,
            FileSizeSharePercent = fileTotalCompressedBytes > 0
                ? (double)colCompressedBytes / fileTotalCompressedBytes * 100.0
                : 0.0,
            CompressionRatio = ComputeRatio(colUncompressedBytes, colCompressedBytes),
            TotalValues = totalValues,
            AverageBytesPerValue = totalValues > 0 ? (double)colCompressedBytes / totalValues : 0.0,
            AverageUncompressedBytesPerValue = totalValues > 0 ? (double)colUncompressedBytes / totalValues : 0.0,
            Encodings = encodingsSet.ToArray(),
            DictionaryPageCount = dictPageCount,
            DictionaryDataPageCount = dictDataPageCount,
            PlainDataPageCount = plainDataPageCount,
            FallbackPlainDataPageCount = fallbackPlainCount,
            DictionaryFallbackRatio = dictFallbackRatio,
            HasDictionaryFallback = dictFallbackRatio > 0.0,
            HasStatistics = hasStatistics,
            StatisticsBytes = statisticsBytes,
            StatisticsValuesRedacted = hasStatistics && !options.IncludeColumnStatisticsValues,
            Statistics = statisticsSummary,
            MinValue = formattedMin,
            MaxValue = formattedMax,
            NullCount = exposedNullCount,
            DistinctCount = exposedDistinctCount,
            NanCount = exposedNanCount,
            HasSizeStatistics = hasSizeStatistics,
            SizeStatisticsBytes = sizeStatisticsBytes,
            UnencodedByteArrayDataBytes = hasUnencodedByteArrayBytes ? unencodedByteArrayBytes : null,
            RepetitionLevelHistogramBytes = repHistBytes,
            DefinitionLevelHistogramBytes = defHistBytes,
            HasColumnIndex = hasColumnIndex,
            ColumnIndexBytes = columnIndexBytes,
            HasOffsetIndex = hasOffsetIndex,
            OffsetIndexBytes = offsetIndexBytes,
            PageIndexSummary = pageIndexSummary,
            HasBloomFilter = hasBloomFilter,
            BloomFilterBytes = bloomFilterBytes
        };
    }

    private static bool DetectTrailingTinyRowGroup(long[] rowCounts, long[] uncompressedSizes)
    {
        var count = rowCounts.Length;
        if (count < 2)
        {
            return false;
        }

        var precedingRows = new long[count - 1];
        var precedingBytes = new long[count - 1];
        Array.Copy(rowCounts, 0, precedingRows, 0, count - 1);
        Array.Copy(uncompressedSizes, 0, precedingBytes, 0, count - 1);
        Array.Sort(precedingRows);
        Array.Sort(precedingBytes);

        var medianPrecedingRows = ComputeMedian(precedingRows);
        var medianPrecedingBytes = ComputeMedian(precedingBytes);
        var lastRows = rowCounts[^1];
        var lastBytes = uncompressedSizes[^1];

        var trailingRowDrop = medianPrecedingRows > 0
            && lastRows < medianPrecedingRows * 0.5
            && precedingRows[0] >= precedingRows[^1] * 0.5;
        var trailingByteDrop = medianPrecedingBytes > 0
            && lastBytes < medianPrecedingBytes * 0.5
            && precedingBytes[0] >= precedingBytes[^1] * 0.5;

        return trailingRowDrop || trailingByteDrop;
    }

    private static double ComputeMedian(long[] sortedValues)
    {
        var length = sortedValues.Length;
        if (length == 0)
        {
            return 0.0;
        }
        var mid = length / 2;
        if ((length & 1) == 1)
        {
            return sortedValues[mid];
        }
        return (sortedValues[mid - 1] + sortedValues[mid]) / 2.0;
    }

    private static double ComputeRatio(long uncompressedBytes, long compressedBytes) =>
        compressedBytes > 0 ? (double)uncompressedBytes / compressedBytes : 0.0;

    private static double ComputeSkewRatio(long minValue, long maxValue)
    {
        if (maxValue <= 0)
        {
            return 0.0;
        }
        if (minValue <= 0)
        {
            return maxValue;
        }
        return (double)maxValue / minValue;
    }

    private static int CompareStatValues(
        PhysicalType physicalType,
        LogicalType logicalType,
        object left,
        object right)
    {
        return physicalType switch
        {
            PhysicalType.Boolean => ((bool)left).CompareTo((bool)right),
            PhysicalType.Int32 when logicalType is IntLogicalType { IsSigned: false } =>
                unchecked((uint)(int)left).CompareTo(unchecked((uint)(int)right)),
            PhysicalType.Int32 => ((int)left).CompareTo((int)right),
            PhysicalType.Int64 when logicalType is IntLogicalType { IsSigned: false } =>
                unchecked((ulong)(long)left).CompareTo(unchecked((ulong)(long)right)),
            PhysicalType.Int64 => ((long)left).CompareTo((long)right),
            PhysicalType.Float => Comparer<float>.Default.Compare((float)left, (float)right),
            PhysicalType.Double => Comparer<double>.Default.Compare((double)left, (double)right),
            PhysicalType.ByteArray or PhysicalType.FixedLenByteArray =>
                ((byte[])left).AsSpan().SequenceCompareTo(((byte[])right).AsSpan()),
            PhysicalType.Int96 => CompareInt96((Int96)left, (Int96)right),
            _ => 0
        };
    }

    private static int CompareInt96(Int96 left, Int96 right)
    {
        var c = left.C.CompareTo(right.C);
        if (c != 0) return c;
        var b = left.B.CompareTo(right.B);
        return b != 0 ? b : left.A.CompareTo(right.A);
    }

    private static string FormatStatValue(
        PhysicalType physicalType,
        LogicalType logicalType,
        object value)
    {
        return physicalType switch
        {
            PhysicalType.Boolean => (bool)value ? "true" : "false",
            PhysicalType.Int32 when logicalType is IntLogicalType { IsSigned: false } =>
                unchecked((uint)(int)value).ToString(CultureInfo.InvariantCulture),
            PhysicalType.Int32 => ((int)value).ToString(CultureInfo.InvariantCulture),
            PhysicalType.Int64 when logicalType is IntLogicalType { IsSigned: false } =>
                unchecked((ulong)(long)value).ToString(CultureInfo.InvariantCulture),
            PhysicalType.Int64 => ((long)value).ToString(CultureInfo.InvariantCulture),
            PhysicalType.Float => ((float)value).ToString("R", CultureInfo.InvariantCulture),
            PhysicalType.Double => ((double)value).ToString("R", CultureInfo.InvariantCulture),
            PhysicalType.ByteArray or PhysicalType.FixedLenByteArray =>
                FormatByteArray((byte[])value, logicalType),
            PhysicalType.Int96 => FormatInt96((Int96)value),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
        };
    }

    private static string FormatByteArray(byte[] bytes, LogicalType logicalType)
    {
        if (logicalType is StringLogicalType or JsonLogicalType or EnumLogicalType)
        {
            return System.Text.Encoding.UTF8.GetString(bytes);
        }
        return Convert.ToHexString(bytes);
    }

    private static string FormatInt96(Int96 value) =>
        FormattableString.Invariant($"{value.A},{value.B},{value.C}");
}
