using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ParquetSharpRust;

public sealed class ColumnChunkMetaData : IDisposable
{
    internal ColumnChunkMetaData(JsonElement metadata)
    {
        _metadata = metadata.Clone();
    }

    public Compression Compression => _metadata.GetProperty("compression").GetString() switch
    {
        "UNCOMPRESSED" => Compression.Uncompressed,
        "SNAPPY" => Compression.Snappy,
        "GZIP" => Compression.Gzip,
        "BROTLI" => Compression.Brotli,
        "ZSTD" => Compression.Zstd,
        "LZ4_RAW" => Compression.Lz4,
        _ => throw new NotSupportedException("The column uses a compression codec not represented by this facade.")
    };
    public ColumnCryptoMetaData? CryptoMetadata =>
        _metadata.TryGetProperty("cryptoMetadata", out var crypto) && crypto.ValueKind == JsonValueKind.Object
            ? new ColumnCryptoMetaData
            {
                EncryptedWithFooterKey = crypto.GetProperty("encryptedWithFooterKey").GetBoolean(),
                KeyMetadata = crypto.GetProperty("keyMetadata").GetString() ?? string.Empty,
                ColumnPath = new Schema.ColumnPath(
                    crypto.GetProperty("path").EnumerateArray().Select(part => part.GetString()!).ToArray())
            }
            : null;
    public long DataPageOffset => _metadata.GetProperty("dataPageOffset").GetInt64();
    public long? DictionaryPageOffset =>
        _metadata.TryGetProperty("dictionaryPageOffset", out var value) && value.ValueKind != JsonValueKind.Null
            ? value.GetInt64()
            : null;
    public Encoding[] Encodings
    {
        get
        {
            var values = _metadata.GetProperty("encodings");
            var result = new Encoding[values.GetArrayLength()];
            var index = 0;
            foreach (var value in values.EnumerateArray())
            {
                result[index++] = ParseEncoding(value.GetString());
            }
            return result;
        }
    }
    public PageEncodingStats[] EncodingStats
    {
        get
        {
            if (!_metadata.TryGetProperty("encodingStats", out var values) || values.ValueKind != JsonValueKind.Array)
                return Array.Empty<PageEncodingStats>();
            var result = new PageEncodingStats[values.GetArrayLength()];
            var index = 0;
            foreach (var value in values.EnumerateArray())
            {
                var pageType = value.GetProperty("pageType").GetString() switch
                {
                    "DATA_PAGE" => PageType.DataPage,
                    "INDEX_PAGE" => PageType.IndexPage,
                    "DICTIONARY_PAGE" => PageType.DictionaryPage,
                    "DATA_PAGE_V2" => PageType.DataPageV2,
                    _ => PageType.Unknown
                };
                var encoding = ParseEncoding(value.GetProperty("encoding").GetString());
                var count = value.GetProperty("count").GetInt32();
                result[index++] = new PageEncodingStats(pageType, encoding, count);
            }
            return result;
        }
    }
    public long FileOffset => _metadata.GetProperty("fileOffset").GetInt64();
    public long? ColumnIndexOffset =>
        _metadata.TryGetProperty("columnIndexOffset", out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt64()
            : null;
    public int? ColumnIndexLength =>
        _metadata.TryGetProperty("columnIndexLength", out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : null;
    public long? OffsetIndexOffset =>
        _metadata.TryGetProperty("offsetIndexOffset", out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt64()
            : null;
    public int? OffsetIndexLength =>
        _metadata.TryGetProperty("offsetIndexLength", out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : null;
    public ColumnIndex? ColumnIndex =>
        _metadata.TryGetProperty("columnIndex", out var value) && value.ValueKind == JsonValueKind.Object
            ? ColumnIndex.Create(value)
            : null;
    public OffsetIndex? OffsetIndex =>
        _metadata.TryGetProperty("offsetIndex", out var value) && value.ValueKind == JsonValueKind.Object
            ? new OffsetIndex(value)
            : null;
    public long? IndexPageOffset =>
        _metadata.TryGetProperty("indexPageOffset", out var value) && value.ValueKind != JsonValueKind.Null
            ? value.GetInt64()
            : null;
    public bool IsStatsSet => _metadata.GetProperty("statistics").ValueKind != JsonValueKind.Null;
    public IReadOnlyDictionary<string, string> KeyValueMetadata
    {
        get
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            if (_metadata.TryGetProperty("keyValueMetadata", out var kv) && kv.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in kv.EnumerateObject())
                    values[property.Name] = property.Value.GetString() ?? string.Empty;
            }
            return values;
        }
    }
    public long NumValues => _metadata.GetProperty("numValues").GetInt64();
    public SizeStatistics? SizeStatistics => _metadata.TryGetProperty("sizeStatistics", out var sizeStatistics)
        && sizeStatistics.ValueKind == JsonValueKind.Object
        ? ParquetSharpRust.SizeStatistics.FromJson(sizeStatistics)
        : null;
    public GeospatialStatistics? GeospatialStatistics => _metadata.TryGetProperty("geospatialStatistics", out var geoStatistics)
        && geoStatistics.ValueKind == JsonValueKind.Object
        ? ParquetSharpRust.GeospatialStatistics.FromJson(geoStatistics)
        : null;
    public Statistics? Statistics => IsStatsSet ? Statistics.Create(_metadata.GetProperty("statistics")) : null;
    public long TotalCompressedSize => _metadata.GetProperty("totalCompressedSize").GetInt64();
    public long TotalUncompressedSize => _metadata.GetProperty("totalUncompressedSize").GetInt64();
    public long? BloomFilterOffset =>
        _metadata.TryGetProperty("bloomFilterOffset", out var offset) && offset.ValueKind != JsonValueKind.Null
            ? offset.GetInt64()
            : null;
    public long? BloomFilterLength =>
        _metadata.TryGetProperty("bloomFilterLength", out var length) && length.ValueKind != JsonValueKind.Null
            ? length.GetInt64()
            : null;
    public PhysicalType Type => _metadata.GetProperty("physicalType").GetString() switch
    {
        "BOOLEAN" => PhysicalType.Boolean,
        "INT32" => PhysicalType.Int32,
        "INT64" => PhysicalType.Int64,
        "FLOAT" => PhysicalType.Float,
        "DOUBLE" => PhysicalType.Double,
        "BYTE_ARRAY" => PhysicalType.ByteArray,
        "FIXED_LEN_BYTE_ARRAY" => PhysicalType.FixedLenByteArray,
        "INT96" => PhysicalType.Int96,
        _ => throw new ParquetException("Reader returned an unsupported physical type.")
    };

    public void Dispose() { }

    private static Encoding ParseEncoding(string? value) => value switch
    {
        "PLAIN" => Encoding.Plain,
        "PLAIN_DICTIONARY" => Encoding.PlainDictionary,
        "RLE" => Encoding.Rle,
        "BIT_PACKED" => Encoding.BitPacked,
        "DELTA_BINARY_PACKED" => Encoding.DeltaBinaryPacked,
        "DELTA_LENGTH_BYTE_ARRAY" => Encoding.DeltaLengthByteArray,
        "DELTA_BYTE_ARRAY" => Encoding.DeltaByteArray,
        "RLE_DICTIONARY" => Encoding.RleDictionary,
        "BYTE_STREAM_SPLIT" => Encoding.ByteStreamSplit,
        "ALP" => Encoding.Alp,
        _ => Encoding.Unknown
    };

    private readonly JsonElement _metadata;
}
