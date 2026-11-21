using System;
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
    public Encoding[] Encodings
    {
        get
        {
            var values = _metadata.GetProperty("encodings");
            var result = new Encoding[values.GetArrayLength()];
            var index = 0;
            foreach (var value in values.EnumerateArray())
            {
                result[index++] = value.GetString() switch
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
    public bool IsStatsSet => _metadata.GetProperty("statistics").ValueKind != JsonValueKind.Null;
    public long NumValues => _metadata.GetProperty("numValues").GetInt64();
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

    private readonly JsonElement _metadata;
}
