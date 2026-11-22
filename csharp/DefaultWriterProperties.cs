namespace ParquetSharpRust;

public static class DefaultWriterProperties
{
    public static bool? EnableDictionary { get; set; }
    public static bool? EnableStatistics { get; set; }
    public static Compression? Compression { get; set; }
    public static int? CompressionLevel { get; set; }
    public static string? CreatedBy { get; set; }
    public static long? DataPagesize { get; set; }
    public static long? DictionaryPagesizeLimit { get; set; }
    public static Encoding? Encoding { get; set; }
    public static long? MaxRowGroupLength { get; set; }
    public static ParquetVersion? Version { get; set; }
    public static long? WriteBatchSize { get; set; }
    public static bool? WritePageIndex { get; set; }
    public static bool? PageChecksumEnabled { get; set; }
    public static bool? EnableBloomFilter { get; set; }
    public static double? BloomFilterFpp { get; set; }
    public static ulong? BloomFilterNdv { get; set; }
    public static ulong? MaxStatisticsSize { get; set; }
    public static SizeStatisticsLevel? SizeStatisticsLevel { get; set; }
}
