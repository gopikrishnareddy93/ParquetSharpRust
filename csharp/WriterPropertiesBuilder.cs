using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ParquetSharpRust.Schema;

namespace ParquetSharpRust;

public sealed class WriterPropertiesBuilder : IDisposable
{
    public WriterPropertiesBuilder() : this(true) { }

    internal WriterPropertiesBuilder(bool useDefaultProperties)
    {
        if (useDefaultProperties) ApplyDefaultProperties();
    }

    public WriterPropertiesBuilder Compression(Compression codec)
    {
        ValidateCodec(codec);
        Codec = codec;
        return this;
    }
    public WriterPropertiesBuilder Compression(string path, Compression codec)
    {
        ValidateCodec(codec);
        Options(path).Codec = codec;
        return this;
    }
    public WriterPropertiesBuilder Compression(ColumnPath path, Compression codec) => Compression(Key(path), codec);
    public WriterPropertiesBuilder CompressionLevel(int compressionLevel) { Level = compressionLevel; return this; }
    public WriterPropertiesBuilder CompressionLevel(string path, int compressionLevel) { Options(path).Level = compressionLevel; return this; }
    public WriterPropertiesBuilder CompressionLevel(ColumnPath path, int compressionLevel) => CompressionLevel(Key(path), compressionLevel);
    public WriterPropertiesBuilder Encoding(Encoding encoding) { DefaultEncoding = ValidateEncoding(encoding); return this; }
    public WriterPropertiesBuilder Encoding(string path, Encoding encoding) { Options(path).Encoding = ValidateEncoding(encoding); return this; }
    public WriterPropertiesBuilder Encoding(ColumnPath path, Encoding encoding) => Encoding(Key(path), encoding);
    public WriterPropertiesBuilder DataPageVersion(ParquetDataPageVersion dataPageVersion)
    {
        if (dataPageVersion != ParquetDataPageVersion.V2)
            throw new NotSupportedException("Only Data Page V2 is supported.");
        PageVersion = dataPageVersion;
        return this;
    }
    public WriterPropertiesBuilder Version(ParquetVersion version)
    {
        if (!Enum.IsDefined(version)) throw new ArgumentOutOfRangeException(nameof(version));
        FormatVersion = version;
        return this;
    }
    public WriterPropertiesBuilder SortingColumns(WriterProperties.SortingColumn[] sortingColumns)
    {
        Sorting = sortingColumns == null
            ? throw new ArgumentNullException(nameof(sortingColumns))
            : (WriterProperties.SortingColumn[])sortingColumns.Clone();
        return this;
    }
    public WriterPropertiesBuilder SortingColumns(params ReadOnlySpan<WriterProperties.SortingColumn> sortingColumns)
    {
        Sorting = sortingColumns.ToArray();
        return this;
    }
    public WriterPropertiesBuilder EnableWritePageIndex() { PageIndexEnabled = true; return this; }
    public WriterPropertiesBuilder DisableWritePageIndex() { PageIndexEnabled = false; return this; }
    public WriterPropertiesBuilder EnableWritePageIndex(string path) { Options(path).PageIndex = true; return this; }
    public WriterPropertiesBuilder EnableWritePageIndex(ColumnPath path) => EnableWritePageIndex(Key(path));
    public WriterPropertiesBuilder DisableWritePageIndex(string path) { Options(path).PageIndex = false; return this; }
    public WriterPropertiesBuilder DisableWritePageIndex(ColumnPath path) => DisableWritePageIndex(Key(path));
    public WriterPropertiesBuilder EnableStoreDecimalAsInteger() { DecimalAsInteger = true; return this; }
    public WriterPropertiesBuilder DisableStoreDecimalAsInteger() { DecimalAsInteger = false; return this; }
    public WriterPropertiesBuilder DisablePageChecksum() { PageChecksum = false; return this; }
    public WriterPropertiesBuilder EnablePageChecksum() { PageChecksum = true; return this; }
    public WriterPropertiesBuilder EnableBloomFilter() { BloomFilterEnabled = true; return this; }
    public WriterPropertiesBuilder EnableBloomFilter(string path) { Options(path).BloomFilter = true; return this; }
    public WriterPropertiesBuilder EnableBloomFilter(ColumnPath path) => EnableBloomFilter(Key(path));
    public WriterPropertiesBuilder DisableBloomFilter() { BloomFilterEnabled = false; return this; }
    public WriterPropertiesBuilder DisableBloomFilter(string path) { Options(path).BloomFilter = false; return this; }
    public WriterPropertiesBuilder DisableBloomFilter(ColumnPath path) => DisableBloomFilter(Key(path));
    public WriterPropertiesBuilder BloomFilterFpp(double fpp)
    {
        DefaultBloomFilterFpp = ValidateFpp(fpp);
        BloomFilterEnabled = true;
        return this;
    }
    public WriterPropertiesBuilder BloomFilterFpp(string path, double fpp)
    {
        var validated = ValidateFpp(fpp);
        var options = Options(path);
        options.BloomFilterFpp = validated;
        options.BloomFilter = true;
        return this;
    }
    public WriterPropertiesBuilder BloomFilterFpp(ColumnPath path, double fpp) => BloomFilterFpp(Key(path), fpp);
    public WriterPropertiesBuilder BloomFilterNdv(ulong ndv)
    {
        DefaultBloomFilterNdv = ValidateNdv(ndv);
        BloomFilterEnabled = true;
        return this;
    }
    public WriterPropertiesBuilder BloomFilterNdv(long ndv)
    {
        if (ndv <= 0) throw new ArgumentOutOfRangeException(nameof(ndv), "Bloom filter NDV must be greater than 0.");
        return BloomFilterNdv((ulong)ndv);
    }
    public WriterPropertiesBuilder BloomFilterNdv(string path, ulong ndv)
    {
        var validated = ValidateNdv(ndv);
        var options = Options(path);
        options.BloomFilterNdv = validated;
        options.BloomFilter = true;
        return this;
    }
    public WriterPropertiesBuilder BloomFilterNdv(string path, long ndv)
    {
        if (ndv <= 0) throw new ArgumentOutOfRangeException(nameof(ndv), "Bloom filter NDV must be greater than 0.");
        return BloomFilterNdv(path, (ulong)ndv);
    }
    public WriterPropertiesBuilder BloomFilterNdv(ColumnPath path, ulong ndv) => BloomFilterNdv(Key(path), ndv);
    public WriterPropertiesBuilder BloomFilterNdv(ColumnPath path, long ndv) => BloomFilterNdv(Key(path), ndv);
    public WriterPropertiesBuilder MemoryPool(MemoryPool memoryPool) => throw new NotImplementedException();
    public WriterPropertiesBuilder SetMaxStatisticsSize(ulong maxStatisticsSize)
    {
        MaxStatisticsSize = maxStatisticsSize;
        return this;
    }
    public WriterPropertiesBuilder SetSizeStatisticsLevel(SizeStatisticsLevel level)
    {
        if (!Enum.IsDefined(level)) throw new ArgumentOutOfRangeException(nameof(level));
        SizeStatisticsLevel = level;
        return this;
    }
    public WriterPropertiesBuilder Encryption(FileEncryptionProperties fileEncryptionProperties)
    {
        FileEncryption = fileEncryptionProperties ?? throw new ArgumentNullException(nameof(fileEncryptionProperties));
        return this;
    }
    public WriterPropertiesBuilder EnableDictionary() { DictionaryEnabled = true; return this; }
    public WriterPropertiesBuilder EnableDictionary(string path) { Options(path).Dictionary = true; return this; }
    public WriterPropertiesBuilder EnableDictionary(ColumnPath path) => EnableDictionary(Key(path));
    public WriterPropertiesBuilder DisableDictionary() { DictionaryEnabled = false; return this; }
    public WriterPropertiesBuilder DisableDictionary(string path) { Options(path).Dictionary = false; return this; }
    public WriterPropertiesBuilder DisableDictionary(ColumnPath path) => DisableDictionary(Key(path));
    public WriterPropertiesBuilder EnableStatistics() { StatisticsEnabled = true; return this; }
    public WriterPropertiesBuilder EnableStatistics(string path) { Options(path).Statistics = true; return this; }
    public WriterPropertiesBuilder EnableStatistics(ColumnPath path) => EnableStatistics(Key(path));
    public WriterPropertiesBuilder DisableStatistics() { StatisticsEnabled = false; return this; }
    public WriterPropertiesBuilder DisableStatistics(string path) { Options(path).Statistics = false; return this; }
    public WriterPropertiesBuilder DisableStatistics(ColumnPath path) => DisableStatistics(Key(path));
    public WriterPropertiesBuilder DataPagesize(long pageSize) { PageSize = Positive(pageSize); return this; }
    public WriterPropertiesBuilder DictionaryPagesizeLimit(long dictionaryPagesizeLimit) { DictionarySize = Positive(dictionaryPagesizeLimit); return this; }
    public WriterPropertiesBuilder MaxRowGroupLength(long maxRowGroupLength) { RowGroupLength = Positive(maxRowGroupLength); return this; }
    public WriterPropertiesBuilder WriteBatchSize(long writeBatchSize) { BatchSize = Positive(writeBatchSize); return this; }
    public WriterPropertiesBuilder CreatedBy(string createdBy) { Creator = createdBy ?? throw new ArgumentNullException(nameof(createdBy)); return this; }
    public WriterProperties Build()
    {
        _ = new UTF8Encoding(false, true).GetByteCount(Creator);
        ValidateLevel(Codec, Level);
        foreach (var options in Columns.Values) ValidateLevel(options.Codec ?? Codec, options.Level ?? Level);
        if (PageVersion != ParquetDataPageVersion.V2)
            throw new NotSupportedException("Only Data Page V2 is supported.");
        if ((PageIndexEnabled && !StatisticsEnabled) || Columns.Values.Any(options =>
                (options.PageIndex ?? PageIndexEnabled) && !(options.Statistics ?? StatisticsEnabled)))
            throw new InvalidOperationException("Page indexes require statistics to be enabled for indexed columns.");
        if (FileEncryption != null && Columns.Values.Any(options =>
                options.PageIndex.HasValue && options.PageIndex.Value != PageIndexEnabled))
            throw new NotSupportedException("Encrypted output does not support per-column page-index overrides.");
        return new WriterProperties(this);
    }
    internal static void ValidateLevel(Compression codec, int? level)
    {
        if (level.HasValue && (codec != ParquetSharpRust.Compression.Gzip
            && codec != ParquetSharpRust.Compression.Brotli && codec != ParquetSharpRust.Compression.Zstd))
            throw new ArgumentException("Compression level requires Gzip, Brotli, or Zstd.");
        if (level.HasValue && (codec == ParquetSharpRust.Compression.Gzip && (level < 0 || level > 9)
            || codec == ParquetSharpRust.Compression.Brotli && (level < 0 || level > 11)
            || codec == ParquetSharpRust.Compression.Zstd && (level < 1 || level > 22)))
            throw new ArgumentOutOfRangeException(nameof(level));
    }
    private static void ValidateCodec(Compression codec)
    {
        if (codec != ParquetSharpRust.Compression.Uncompressed && codec != ParquetSharpRust.Compression.Snappy
            && codec != ParquetSharpRust.Compression.Gzip && codec != ParquetSharpRust.Compression.Brotli
            && codec != ParquetSharpRust.Compression.Zstd && codec != ParquetSharpRust.Compression.Lz4
            && codec != ParquetSharpRust.Compression.Lz4Frame)
            throw new NotSupportedException($"Unsupported compression {codec}.");
    }
    private static Encoding ValidateEncoding(Encoding encoding) => encoding switch
    {
        ParquetSharpRust.Encoding.Plain or ParquetSharpRust.Encoding.Rle
            or ParquetSharpRust.Encoding.DeltaBinaryPacked or ParquetSharpRust.Encoding.DeltaLengthByteArray
            or ParquetSharpRust.Encoding.DeltaByteArray or ParquetSharpRust.Encoding.ByteStreamSplit
            or ParquetSharpRust.Encoding.Alp => encoding,
        ParquetSharpRust.Encoding.PlainDictionary or ParquetSharpRust.Encoding.RleDictionary =>
            throw new ArgumentException("Dictionary encodings are selected by dictionary settings, not fallback encoding.", nameof(encoding)),
        ParquetSharpRust.Encoding.BitPacked =>
            throw new NotSupportedException("Bit-packed data encoding is deprecated and unsupported."),
        _ => throw new NotSupportedException($"Unsupported encoding {encoding}.")
    };
    internal static string Key(ColumnPath path) => (path ?? throw new ArgumentNullException(nameof(path))).ToDotString();
    private ColumnOptions Options(string path)
    {
        ColumnPath.Validate(path, nameof(path));
        if (!Columns.TryGetValue(path, out var options)) Columns.Add(path, options = new ColumnOptions());
        return options;
    }
    public void Dispose() { }

    private void ApplyDefaultProperties()
    {
        if (DefaultWriterProperties.Compression.HasValue) Compression(DefaultWriterProperties.Compression.Value);
        if (DefaultWriterProperties.CompressionLevel.HasValue) CompressionLevel(DefaultWriterProperties.CompressionLevel.Value);
        if (DefaultWriterProperties.CreatedBy != null) CreatedBy(DefaultWriterProperties.CreatedBy);
        if (DefaultWriterProperties.DataPagesize.HasValue) DataPagesize(DefaultWriterProperties.DataPagesize.Value);
        if (DefaultWriterProperties.DictionaryPagesizeLimit.HasValue)
            DictionaryPagesizeLimit(DefaultWriterProperties.DictionaryPagesizeLimit.Value);
        if (DefaultWriterProperties.EnableDictionary.HasValue)
        {
            if (DefaultWriterProperties.EnableDictionary.Value) EnableDictionary();
            else DisableDictionary();
        }
        if (DefaultWriterProperties.EnableStatistics.HasValue)
        {
            if (DefaultWriterProperties.EnableStatistics.Value) EnableStatistics();
            else DisableStatistics();
        }
        if (DefaultWriterProperties.Encoding.HasValue) Encoding(DefaultWriterProperties.Encoding.Value);
        if (DefaultWriterProperties.MaxRowGroupLength.HasValue)
            MaxRowGroupLength(DefaultWriterProperties.MaxRowGroupLength.Value);
        if (DefaultWriterProperties.WriteBatchSize.HasValue) WriteBatchSize(DefaultWriterProperties.WriteBatchSize.Value);
        if (DefaultWriterProperties.WritePageIndex.HasValue)
        {
            if (DefaultWriterProperties.WritePageIndex.Value) EnableWritePageIndex();
            else DisableWritePageIndex();
        }
        if (DefaultWriterProperties.PageChecksumEnabled.HasValue)
        {
            if (DefaultWriterProperties.PageChecksumEnabled.Value) EnablePageChecksum();
            else DisablePageChecksum();
        }
        if (DefaultWriterProperties.BloomFilterFpp.HasValue)
            BloomFilterFpp(DefaultWriterProperties.BloomFilterFpp.Value);
        if (DefaultWriterProperties.BloomFilterNdv.HasValue)
            BloomFilterNdv(DefaultWriterProperties.BloomFilterNdv.Value);
        if (DefaultWriterProperties.EnableBloomFilter.HasValue)
        {
            if (DefaultWriterProperties.EnableBloomFilter.Value) EnableBloomFilter();
            else DisableBloomFilter();
        }
        if (DefaultWriterProperties.Version.HasValue)
            Version(DefaultWriterProperties.Version.Value);
        if (DefaultWriterProperties.MaxStatisticsSize.HasValue)
            SetMaxStatisticsSize(DefaultWriterProperties.MaxStatisticsSize.Value);
        if (DefaultWriterProperties.SizeStatisticsLevel.HasValue)
            SetSizeStatisticsLevel(DefaultWriterProperties.SizeStatisticsLevel.Value);
    }
    private static double ValidateFpp(double fpp)
    {
        if (!double.IsFinite(fpp) || fpp <= 0.0 || fpp >= 1.0)
            throw new ArgumentOutOfRangeException(nameof(fpp), "Bloom filter FPP must be strictly between 0.0 and 1.0.");
        return fpp;
    }
    private static ulong ValidateNdv(ulong ndv)
    {
        if (ndv == 0)
            throw new ArgumentOutOfRangeException(nameof(ndv), "Bloom filter NDV must be greater than 0.");
        return ndv;
    }
    private static long Positive(long value)
    {
        if (value <= 0 || value > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(value));
        return value;
    }
    internal Compression Codec = ParquetSharpRust.Compression.Uncompressed;
    internal Encoding DefaultEncoding = ParquetSharpRust.Encoding.Unknown;
    internal ParquetDataPageVersion PageVersion = ParquetDataPageVersion.V2;
    internal ParquetVersion FormatVersion = ParquetVersion.PARQUET_2_LATEST;
    internal bool PageIndexEnabled;
    internal bool PageChecksum;
    internal bool BloomFilterEnabled;
    internal double DefaultBloomFilterFpp = 0.05;
    internal ulong? DefaultBloomFilterNdv;
    internal bool DecimalAsInteger;
    internal SizeStatisticsLevel SizeStatisticsLevel = SizeStatisticsLevel.PageAndColumnChunk;
    internal ulong MaxStatisticsSize = 4096;
    internal WriterProperties.SortingColumn[] Sorting = Array.Empty<WriterProperties.SortingColumn>();
    internal int? Level;
    internal bool? DictionaryEnabled;
    internal bool StatisticsEnabled = true;
    internal long PageSize = 1024 * 1024;
    internal long DictionarySize = 1024 * 1024;
    internal long RowGroupLength = 1024 * 1024;
    internal long BatchSize = 1024;
    internal string Creator = "ParquetSharpRust";
    internal FileEncryptionProperties? FileEncryption;
    internal readonly Dictionary<string, ColumnOptions> Columns = new(StringComparer.Ordinal);
}

internal sealed class ColumnOptions
{
    internal Encoding? Encoding;
    internal Compression? Codec;
    internal int? Level;
    internal bool? Dictionary;
    internal bool? Statistics;
    internal bool? PageIndex;
    internal bool? BloomFilter;
    internal double? BloomFilterFpp;
    internal ulong? BloomFilterNdv;
    internal ColumnOptions Copy() => new()
    {
        Encoding = Encoding,
        Codec = Codec,
        Level = Level,
        Dictionary = Dictionary,
        Statistics = Statistics,
        PageIndex = PageIndex,
        BloomFilter = BloomFilter,
        BloomFilterFpp = BloomFilterFpp,
        BloomFilterNdv = BloomFilterNdv
    };
}
