using System;
using System.Collections.Generic;
using ParquetSharpRust.Schema;

namespace ParquetSharpRust;

public sealed class WriterProperties : IDisposable
{
    internal WriterProperties(WriterPropertiesBuilder builder)
    {
        Codec = builder.Codec; Level = builder.Level; DefaultDictionaryEnabled = builder.DictionaryEnabled;
        DefaultEncoding = builder.DefaultEncoding;
        DataPageVersion = builder.PageVersion;
        Version = builder.FormatVersion;
        WritePageIndex = builder.PageIndexEnabled;
        PageChecksumEnabled = builder.PageChecksum;
        DefaultBloomFilterEnabled = builder.BloomFilterEnabled;
        DefaultBloomFilterFpp = builder.DefaultBloomFilterFpp;
        DefaultBloomFilterNdv = builder.DefaultBloomFilterNdv;
        StoreDecimalAsInteger = builder.DecimalAsInteger;
        SizeStatisticsLevel = builder.SizeStatisticsLevel;
        DefaultMaxStatisticsSize = builder.MaxStatisticsSize;
        Sorting = (SortingColumn[])builder.Sorting.Clone();
        DefaultStatisticsEnabled = builder.StatisticsEnabled; DataPageSize = builder.PageSize;
        DictionaryPagesizeLimit = builder.DictionarySize; MaxRowGroupLength = builder.RowGroupLength;
        WriteBatchSize = builder.BatchSize; CreatedBy = builder.Creator;
        FileEncryptionProperties = builder.FileEncryption;
        var columns = new Dictionary<string, ColumnOptions>(StringComparer.Ordinal);
        foreach (var entry in builder.Columns) columns.Add(entry.Key, entry.Value.Copy());
        Columns = columns;
    }

    public static WriterProperties GetDefaultWriterProperties() => new WriterPropertiesBuilder(false).Build();
    public string CreatedBy { get; }
    public long DataPageSize { get; }
    public long DictionaryPagesizeLimit { get; }
    public long MaxRowGroupLength { get; }
    public long WriteBatchSize { get; }
    public Compression Compression(ColumnPath path) => Options(path)?.Codec ?? Codec;
    public int CompressionLevel(ColumnPath path) => Options(path)?.Level ?? Level ?? int.MinValue;
    public bool DictionaryEnabled(ColumnPath path) => Options(path)?.Dictionary ?? DefaultDictionaryEnabled ?? false;
    public bool StatisticsEnabled(ColumnPath path) => Options(path)?.Statistics ?? DefaultStatisticsEnabled;
    public Encoding Encoding(ColumnPath path) => Options(path)?.Encoding ?? DefaultEncoding;
    public Encoding DictionaryIndexEncoding => ParquetSharpRust.Encoding.RleDictionary;
    public Encoding DictionaryPageEncoding => ParquetSharpRust.Encoding.Plain;
    public bool WritePageIndexForPath(ColumnPath path) => Options(path)?.PageIndex ?? WritePageIndex;
    public bool BloomFilterEnabled(ColumnPath path) => Options(path)?.BloomFilter ?? DefaultBloomFilterEnabled;
    public bool BloomFilterEnabled(string path) => BloomFilterEnabled(new ColumnPath(path ?? throw new ArgumentNullException(nameof(path))));
    public double BloomFilterFpp(ColumnPath path) => Options(path)?.BloomFilterFpp ?? DefaultBloomFilterFpp;
    public double BloomFilterFpp(string path) => BloomFilterFpp(new ColumnPath(path ?? throw new ArgumentNullException(nameof(path))));
    public ulong BloomFilterNdv(ColumnPath path) => Options(path)?.BloomFilterNdv ?? DefaultBloomFilterNdv ?? (ulong)MaxRowGroupLength;
    public ulong BloomFilterNdv(string path) => BloomFilterNdv(new ColumnPath(path ?? throw new ArgumentNullException(nameof(path))));
    public ParquetDataPageVersion DataPageVersion { get; }
    public ParquetVersion Version { get; }
    public bool WritePageIndex { get; }
    public bool PageChecksumEnabled { get; }
    public bool DefaultBloomFilterEnabled { get; }
    public double DefaultBloomFilterFpp { get; }
    public ulong? DefaultBloomFilterNdv { get; }
    public bool StoreDecimalAsInteger { get; }
    public FileEncryptionProperties? FileEncryptionProperties { get; }
    public MemoryPool MemoryPool => throw new NotImplementedException();
    public SizeStatisticsLevel SizeStatisticsLevel { get; }
    public ulong MaxStatisticsSize(ColumnPath path)
    {
        _ = WriterPropertiesBuilder.Key(path);
        return DefaultMaxStatisticsSize;
    }

    public SortingColumn[] SortingColumns() => (SortingColumn[])Sorting.Clone();
    private ColumnOptions? Options(ColumnPath path) => Columns.TryGetValue(WriterPropertiesBuilder.Key(path), out var options) ? options : null;
    internal Compression Codec { get; }
    internal Encoding DefaultEncoding { get; }
    internal ulong DefaultMaxStatisticsSize { get; }
    private SortingColumn[] Sorting { get; }
    internal int? Level { get; }
    internal bool? DefaultDictionaryEnabled { get; }
    internal bool DefaultStatisticsEnabled { get; }
    internal IReadOnlyDictionary<string, ColumnOptions> Columns { get; }
    public void Dispose() { }

    public readonly struct SortingColumn : IEquatable<SortingColumn>
    {
        public SortingColumn(int columnIndex, bool isDescending = false, bool nullsFirst = false)
        {
            if (columnIndex < 0) throw new ArgumentOutOfRangeException(nameof(columnIndex));
            ColumnIndex = columnIndex;
            IsDescending = isDescending;
            NullsFirst = nullsFirst;
        }

        public int ColumnIndex { get; }
        public bool IsDescending { get; }
        public bool NullsFirst { get; }
        public bool Equals(SortingColumn other) =>
            ColumnIndex == other.ColumnIndex && IsDescending == other.IsDescending && NullsFirst == other.NullsFirst;
        public override bool Equals(object? obj) => obj is SortingColumn other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(ColumnIndex, IsDescending, NullsFirst);
        public static bool operator ==(SortingColumn left, SortingColumn right) => left.Equals(right);
        public static bool operator !=(SortingColumn left, SortingColumn right) => !left.Equals(right);
    }
}
