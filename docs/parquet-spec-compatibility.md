# Apache Parquet Specification Compatibility Matrix

This document compares **`ParquetSharpRust`** (backed by the Rust `parquet` crate `60.2.0` and `parquet-variant` `60.2.0`) against the latest official [Apache Parquet format specification](https://github.com/apache/parquet-format) (`apache/parquet-format` master / v2.14.0+).

**Legend:**
- **✅ Supported** — Implemented end-to-end across C# API and Rust FFI
- **🟡 Partial** — Supported in the underlying Rust `parquet` crate or read-only, or limited by .NET / C# facade constraints
- **❌ Unsupported** — Not exposed or throws `NotSupportedException` / `NotImplementedException`

---

## 1. Physical Types (`Type` in `parquet.thrift`)

| Physical Type | Spec ID | Read | Write | Notes & C# Surface |
|---|---:|:---:|:---:|---|
| `BOOLEAN` | 0 | ✅ | ✅ | `PhysicalType.Boolean` (`bool`) |
| `INT32` | 1 | ✅ | ✅ | `PhysicalType.Int32` (`int`) |
| `INT64` | 2 | ✅ | ✅ | `PhysicalType.Int64` (`long`) |
| `INT96` *(deprecated)* | 3 | ✅ | ✅ | `PhysicalType.Int96` (`Int96`). Also coerced to `TimestampArray` by `Arrow.FileReader` via `CoerceInt96TimestampUnit`. |
| `FLOAT` | 4 | ✅ | ✅ | `PhysicalType.Float` (`float`) |
| `DOUBLE` | 5 | ✅ | ✅ | `PhysicalType.Double` (`double`) |
| `BYTE_ARRAY` | 6 | ✅ | ✅ | `PhysicalType.ByteArray` (`ByteArray` / `byte[]`) |
| `FIXED_LEN_BYTE_ARRAY` | 7 | ✅ | ✅ | `PhysicalType.FixedLenByteArray` (`FixedLenByteArray` / `byte[]`) |

---

## 2. Logical Types (`LogicalType` in `parquet.thrift`)

| Logical Type | Spec Version | Read | Write | Underlying `parquet 60.2` | Tracking Issue & Notes |
|---|---|:---:|:---:|:---:|---|
| `STRING` (`UTF8`) | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.String()` (`string`, `byte[]`) |
| `MAP` | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.Map()` (`IReadOnlyDictionary<K,V>`, `KeyValuePair<K,V>[]`, Arrow `MapArray`) |
| `LIST` | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.List()` (`T[]`, `Nested<T>`, Arrow `ListArray` / `LargeListArray` / `FixedSizeListArray`) |
| `ENUM` | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.Enum()` (`string`, `byte[]`) |
| `DECIMAL` | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.Decimal(precision, scale)`. Supports `BYTE_ARRAY`, `FIXED_LEN_BYTE_ARRAY`, and `INT32`/`INT64` (via `EnableStoreDecimalAsInteger()`), plus `scale == precision`. Managed `decimal` column APIs cap precision at 29 digits (`scale <= min(precision, 28)`); shredded `Variant` decimals validate up to 38 digits. |
| `DATE` | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.Date()` (`Date`, `DateOnly`, `DateTime`) |
| `TIME` (`MILLIS`, `MICROS`, `NANOS`) | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.Time(isAdjustedToUtc, TimeUnit)` (`TimeSpan`, `TimeOnly`, `TimeSpanNanos`) |
| `TIMESTAMP` (`MILLIS`, `MICROS`, `NANOS`) | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.Timestamp(isAdjustedToUtc, TimeUnit)` (`DateTime`, `DateTimeOffset`, `DateTimeNanos`) |
| `INTERVAL` | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.Interval()` (12-byte `FIXED_LEN_BYTE_ARRAY` mapped to `byte[]` or Arrow `IntervalArray`) |
| `INTEGER` (8/16/32/64, signed/unsigned) | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.Int(bitWidth, isSigned)` (`sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`) |
| `UNKNOWN` (`NullType`) | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.Null()` (`NullLogicalType`) |
| `JSON` | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.Json()` (`string`, `byte[]`) |
| `BSON` | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.Bson()` (`byte[]`, `string`) |
| `UUID` | 2.4.0 | ✅ | ✅ | ✅ | `LogicalType.Uuid()` (`Guid` on 16-byte `FIXED_LEN_BYTE_ARRAY`) |
| `FLOAT16` | 2.10.0 | ✅ | ✅ | ✅ | `LogicalType.Float16()` (`System.Half` on 2-byte `FIXED_LEN_BYTE_ARRAY`) |
| `VARIANT` (v1, unshredded & shredded) | 2.11.0 | ✅ | ✅ | ✅ | `LogicalType.Variant(specificationVersion = 1)`, `VariantValue`, `RowGroupWriter.WriteVariant`, `RowGroupReader.ReadVariant` |
| `GEOMETRY` (WKB, `crs`) | 2.11.0 | ✅ | ✅ | ✅ | `LogicalType.Geometry(string? crs = null)` (`GeometryLogicalType` on `BYTE_ARRAY`, physical `ByteArray` / logical `byte[]` / Arrow `BinaryArray`, and automatic `GeospatialStatistics` computation) |
| `GEOGRAPHY` (WKB, `crs`, `algorithm`) | 2.11.0 | ✅ | ✅ | ✅ | `LogicalType.Geography(string? crs = null, EdgeInterpolationAlgorithm algorithm = EdgeInterpolationAlgorithm.Spherical)` (`GeographyLogicalType` on `BYTE_ARRAY`, `EdgeInterpolationAlgorithm`: `Spherical`, `Vincenty`, `Thomas`, `Andoyer`, `Karney`) |
| `FILE` (`FileType` group annotation) | 2.14.0 | ✅ | ✅ | ✅ | `LogicalType.File()` (`FileLogicalType` on `Schema.GroupNode` with required `uri` `STRING` leaf and optional `offset` `INT64 >= 0`, `size` `INT64 >= 0`, and `data` `BYTE_ARRAY` leaves) |
| `FINITE_VECTOR` (`FiniteVectorType` on 3-level list) | Post-2.14 | ❌ | ❌ | ❌ | Not yet in `parquet 60.2.0` or C# `LogicalType` (Arrow `FixedSizeListArray` uses a standard `LIST` group with Arrow schema metadata). |

---

## 3. Encodings (`Encoding` in `parquet.thrift`)

| Encoding | Spec ID | Spec Version | Read | Write | Tracking Issue & Notes |
|---|---:|---|:---:|:---:|---|
| `PLAIN` | 0 | 2.0.0 | ✅ | ✅ | `Encoding.Plain` |
| `PLAIN_DICTIONARY` *(deprecated)* | 2 | 2.0.0 | ✅ | ✅ | `Encoding.PlainDictionary` (emitted when `WriterVersion.Parquet_1_0` is configured with dictionary encoding) |
| `RLE` | 3 | 2.0.0 | ✅ | ✅ | `Encoding.Rle` (repetition/definition levels and `BOOLEAN` columns) |
| `BIT_PACKED` *(deprecated)* | 4 | 2.0.0 | 🟡 | ❌ | `Encoding.BitPacked` (decoded for legacy level streams; rejected as a writer fallback encoding) |
| `DELTA_BINARY_PACKED` | 5 | 2.0.0 | ✅ | ✅ | `Encoding.DeltaBinaryPacked` (`INT32`, `INT64`) |
| `DELTA_LENGTH_BYTE_ARRAY` | 6 | 2.0.0 | ✅ | ✅ | `Encoding.DeltaLengthByteArray` (`BYTE_ARRAY`) |
| `DELTA_BYTE_ARRAY` | 7 | 2.0.0 | ✅ | ✅ | `Encoding.DeltaByteArray` (`BYTE_ARRAY`, `FIXED_LEN_BYTE_ARRAY`) |
| `RLE_DICTIONARY` | 8 | 2.0.0 | ✅ | ✅ | `Encoding.RleDictionary` (default dictionary encoding for `PARQUET_2_0` / `PARQUET_2_4` / `PARQUET_2_6`) |
| `BYTE_STREAM_SPLIT` | 9 | 2.8.0 / 2.11.0 | ✅ | ✅ | `Encoding.ByteStreamSplit` (supports `FLOAT`, `DOUBLE`, `INT32`, `INT64`, and `FIXED_LEN_BYTE_ARRAY` per Parquet 2.11) |
| `ALP` (Adaptive Lossless Floating-Point) | 10 | 2.14.0 | ✅ | ✅ | `Encoding.Alp` (`FLOAT`, `DOUBLE`) |

---

## 4. Compression Codecs (`CompressionCodec` in `parquet.thrift`)

| Codec | Spec ID | Spec Version | Read | Write | Underlying `parquet 60.2` | Tracking Issue & Notes |
|---|---:|---|:---:|:---:|:---:|---|
| `UNCOMPRESSED` | 0 | 2.0.0 | ✅ | ✅ | ✅ | `Compression.Uncompressed` |
| `SNAPPY` | 1 | 2.0.0 | ✅ | ✅ | ✅ | `Compression.Snappy` |
| `GZIP` | 2 | 2.0.0 | ✅ | ✅ | ✅ | `Compression.Gzip` (supports compression levels `0..9`, pure-Rust `zlib-rs` backend) |
| `LZO` | 3 | 2.0.0 | ❌ | ❌ | ❌ | `Compression.Lzo` (legacy codec; unsupported in `parquet` crate and intentionally not planned) |
| `BROTLI` | 4 | 2.4.0 | ✅ | ✅ | ✅ | `Compression.Brotli` (supports compression levels `0..11`, pure-Rust `brotli` backend) |
| `LZ4` *(deprecated Hadoop frame)* | 5 | 2.4.0 | ❌ | ❌ | ✅ *(not exposed)* | `Compression.Lz4Hadoop` — Deprecated in Parquet 2.9.0 in favor of `LZ4_RAW`; intentionally not planned. |
| `ZSTD` | 6 | 2.4.0 | ✅ | ✅ | ✅ | `Compression.Zstd` (supports compression levels `1..22`) |
| `LZ4_RAW` | 7 | 2.9.0 | ✅ | ✅ | ✅ | `Compression.Lz4` / `Compression.Lz4Frame` (pure-Rust `lz4_flex` backend; `ColumnChunkMetaData.Compression` reports `Compression.Lz4`) |

---

## 5. Pages, Checksums, Page Index, & Bloom Filters

| Feature | Spec Version | Read | Write | Underlying `parquet 60.2` | Tracking Issue & Notes |
|---|---|:---:|:---:|:---:|---|
| Data Page V1 (`DataPageHeader`) | 2.0.0 | ✅ | ❌ | ✅ | Decoded on read; writing legacy V1 pages (`ParquetDataPageVersion.V1`) is intentionally not planned (`V2` is the sole writer format). |
| Data Page V2 (`DataPageHeaderV2`) | 2.0.0 | ✅ | ✅ | ✅ | Default and supported write mode (`ParquetDataPageVersion.V2`). |
| Dictionary Page (`DictionaryPageHeader`) | 2.0.0 | ✅ | ✅ | ✅ | Type-based default policy (enabled for string/binary, disabled for numeric/temporal/UUID unless overridden). |
| Page CRC32 Checksums (`PageHeader.crc`) | 2.0.0 / 2.6.0 | ✅ | ✅ | ✅ | `WriterPropertiesBuilder.EnablePageChecksum()` / `DisablePageChecksum()`, `DefaultWriterProperties.PageChecksumEnabled`, `WriterProperties.PageChecksumEnabled`, and `ReaderProperties.EnablePageChecksumVerification()` / `DisablePageChecksumVerification()` (`PageChecksumVerification`). |
| Page Index Writing (`ColumnIndex` & `OffsetIndex`) | 2.4.0 | — | ✅ | ✅ | `WriterPropertiesBuilder.EnableWritePageIndex()` / `DisableWritePageIndex()` (globally and per column). |
| Page Index Reading / Inspection (`ColumnIndex` & `OffsetIndex`) | 2.4.0 | ✅ | — | ✅ | `ColumnIndex`, `ColumnIndex<TValue>`, `OffsetIndex`, `PageLocation`, `BoundaryOrder`, `ColumnChunkMetaData.ColumnIndex` / `OffsetIndex` (plus `ColumnIndexOffset`/`Length` and `OffsetIndexOffset`/`Length`), `RowGroupMetaData.GetColumnIndex` / `GetOffsetIndex`, `RowGroupReader.GetColumnIndex` / `GetOffsetIndex`, and `ParquetFileReader.GetColumnIndex` / `GetOffsetIndex`. |
| Split-Block Bloom Filters (`BloomFilterHeader`, `XXHASH`) | 2.7.0 / 2.10.0 | ✅ | ✅ | ✅ | `WriterPropertiesBuilder.EnableBloomFilter` / `DisableBloomFilter` / `BloomFilterFpp` / `BloomFilterNdv` (globally and per column), `ColumnChunkMetaData.BloomFilterOffset` / `BloomFilterLength`, and `RowGroupReader.GetBloomFilter(int columnIndex)` returning `BloomFilter?` (`Contains`, `FindHash`, `ComputeHash`, `HashBytes`, `ByteSize`, `BlockCount`, `GetBitsetBytes`). Supported on unencrypted columns (including inside encrypted files); enabling a Bloom filter on an encrypted column throws `ParquetException` (`parquet 60.2.0`). |

---

## 6. Statistics, Sorting, & Column Orders

| Feature | Spec Version | Read | Write | Underlying `parquet 60.2` | Tracking Issue & Notes |
|---|---|:---:|:---:|:---:|---|
| `Statistics` (`min_value`, `max_value`, `null_count`, `distinct_count`) | 2.4.0 | ✅ | ✅ | ✅ | `ColumnChunkMetaData.Statistics` (`Statistics<TValue>`), `EnableStatistics` / `DisableStatistics`. |
| `Statistics` exactness flags (`is_min_value_exact`, `is_max_value_exact`) | 2.10.0 | ✅ | ✅ | ✅ | `WriterPropertiesBuilder.SetMaxStatisticsSize(ulong)`, `WriterProperties.MaxStatisticsSize(ColumnPath)`, and `Statistics.IsMinValueExact` / `Statistics.IsMaxValueExact`. |
| `Statistics.nan_count` & `ColumnIndex.nan_counts` | 2.12.0+ | ✅ | ✅ | ✅ | `Statistics.HasNanCount`, `Statistics.NanCount`, `ColumnIndex.NanCounts`, and `ColumnIndex.GetNanCount(int pageIndex)`. |
| `SizeStatistics` (`unencoded_byte_array_data_bytes`, level histograms) | 2.10.0 | ✅ | ✅ | ✅ | `WriterPropertiesBuilder.SetSizeStatisticsLevel(SizeStatisticsLevel)` (`None`, `ColumnChunk`, `PageAndColumnChunk`), `ColumnChunkMetaData.SizeStatistics` (`SizeStatistics`), `OffsetIndex.UnencodedByteArrayDataBytes`, and `ColumnIndex.RepetitionLevelHistograms` / `DefinitionLevelHistograms`. |
| `GeospatialStatistics` (`BoundingBox`, `geospatial_types`) | 2.11.0 | ✅ | ✅ | ✅ | `ColumnChunkMetaData.GeospatialStatistics` (`GeospatialStatistics` with 2D/Z/M/ZM `BoundingBox` and distinct ISO WKB `GeospatialTypes` computed automatically when writing `GEOMETRY` columns). |
| `SortingColumn` (`RowGroup.sorting_columns`) | 2.4.0 | ✅ | ✅ | ✅ | `WriterPropertiesBuilder.SortingColumns(...)`, `RowGroupMetaData.SortingColumns()`. |
| `ColumnOrder.TYPE_DEFINED_ORDER` | 2.4.0 | ✅ | ✅ | ✅ | `ColumnOrder.TypeDefinedOrder` (`SortOrder.Signed`, `SortOrder.Unsigned`, `SortOrder.Unknown`). |
| `ColumnOrder.IEEE_754_TOTAL_ORDER` | Post-2.12 | ✅ | 🟡 | 🟡 | `ColumnOrder.Ieee754TotalOrder` / `ColumnOrder.IEEE_754_TOTAL_ORDER` exposed on `ColumnOrder`, `ColumnDescriptor.ColumnOrder`, and `PrimitiveNode.ColumnOrder` (wired from `FileMetaData.column_orders`). |

---

## 7. Schema, Nested Structures, & File Metadata

| Feature | Spec Version | Read | Write | Tracking Issue & Notes |
|---|---|:---:|:---:|---|
| Required & Optional `GroupNode` (Structs) | 2.0.0 | ✅ | ✅ | Supported in explicit schemas and `Arrow` (`StructArray`). |
| Canonical 3-level `LIST` & `MAP` | 2.0.0 | ✅ | ✅ | Supported in physical, logical, and Arrow readers/writers. |
| Legacy 1-level repeated primitives & 2-level `LIST` | 2.0.0 | 🟡 | ❌ | `Arrow.FileReader` supports reading legacy list layouts; low-level `ColumnReader`/`ColumnWriter` enforce canonical 3-level `LIST`/`MAP` (legacy layouts are intentionally not planned). |
| `SchemaElement.field_id` (`FieldId`) | 2.0.0 | ✅ | ✅ | Preserved on `Node`, `GroupNode`, `PrimitiveNode`, and Arrow field metadata (`PARQUET:field_id`). |
| File `key_value_metadata` | 2.0.0 | ✅ | ✅ | `ParquetFileWriter` `keyValueMetadata` argument and `FileMetaData.KeyValueMetadata`. |
| Extended `RowGroupMetaData` fields (`total_compressed_size`, `file_offset`, `ordinal`) | 2.6.0 / 2.7.0 | ✅ | — | `RowGroupMetaData.TotalCompressedSize`, `RowGroupMetaData.FileOffset`, and `RowGroupMetaData.Ordinal` (plus `FileMetaData.RowGroup(int i)`). |
| Extended `ColumnChunkMetaData` fields (`encoding_stats`, `key_value_metadata`, page/index offsets) | 2.4.0 / 2.7.0 | ✅ | — | `ColumnChunkMetaData.DataPageOffset`, `DictionaryPageOffset`, `IndexPageOffset`, `ColumnIndexOffset`, `ColumnIndexLength`, `OffsetIndexOffset`, `OffsetIndexLength`, `BloomFilterOffset`, `BloomFilterLength`, `EncodingStats` (`PageEncodingStats[]` / `PageType`), and `KeyValueMetadata`. |

---

## 8. Modular Encryption (`Encryption.md` / Parquet 2.7.0)

| Feature | Spec Version | Read | Write | Underlying `parquet 60.2` | Tracking Issue & Notes |
|---|---|:---:|:---:|:---:|---|
| `AES_GCM_V1` (128-bit & 256-bit keys) | 2.7.0 | ✅ | ✅ | ✅ | `ParquetCipher.AesGcmV1` |
| `AES_GCM_CTR_V1` | 2.7.0 | ❌ | ❌ | ❌ | [#24](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/24) — `ParquetCipher.AesGcmCtrV1` is not yet implemented upstream in `arrow-rs` (`parquet` crate). |
| 192-bit AES keys | 2.7.0 | ❌ | ❌ | ❌ | [#24](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/24) — Only 16-byte (128-bit) and 32-byte (256-bit) keys are supported by `arrow-rs`. |
| Encrypted footer & plaintext footer modes | 2.7.0 | ✅ | ✅ | ✅ | `FileEncryptionPropertiesBuilder.SetPlaintextFooter()` |
| Uniform & per-column keys (`ColumnEncryptionProperties`) | 2.7.0 | ✅ | ✅ | ✅ | `ColumnEncryptionPropertiesBuilder`, `ColumnDecryptionPropertiesBuilder`, `DecryptionKeyRetriever` |
| KMS Client (`IKmsClient`, `CryptoFactory`, internal key material `PKMT1`) | 2.7.0 | ✅ | ✅ | ✅ | `ParquetSharpRust.Encryption.CryptoFactory`, `KeyMaterial` |
| Encrypted repeated columns on low-level `ColumnReader` | 2.7.0 | ✅ | ✅ | ✅ | Canonical 3-level `LIST` and `MAP` columns (including nested lists, lists of structs, and single-column `MAP` key/value projection) are supported across `ParquetFileWriter`, `ColumnReader`, and `Arrow.FileReader`. |
| File AAD prefix, `AadPrefixVerifier`, `PlaintextFilesAllowed`, & `RotateMasterKeys` | 2.7.0 | ❌ | ❌ | 🟡 | [#24](https://github.com/gopikrishnareddy93/ParquetSharpRust/issues/24) — `FileAad`, `AadPrefixVerifier`, `PlaintextFilesAllowed` (supported in `parquet 60.2.0`), and `CryptoFactory.RotateMasterKeys` currently throw `NotImplementedException`. |
