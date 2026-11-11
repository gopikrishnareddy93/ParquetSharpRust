# 0.2.0

## Highlights

- Added Apache Parquet `VARIANT` logical type support (`LogicalType.Variant`, `VariantLogicalType`, `VariantValue`, `RowGroupWriter.WriteVariant`, and `RowGroupReader.ReadVariant`), covering both non-shredded (`metadata` + `value`) and shredded (`metadata` + optional `value` + `typed_value` scalar, object, or list) Variant columns.
- Added `Float16` (`Half`), `Interval` (12-byte `byte[]`), and `Null` (`LogicalType.Null()`) logical type support across column, row/tuple, and Arrow APIs.

# 0.1.0

## Highlights

- First stable version of ParquetSharpRust. The NuGet package ID remains `PackageTest.a74c9e2b`; the assembly and namespace are `ParquetSharpRust`.
- .NET 8, .NET 10, and .NET 11 managed assets with bundled native libraries for Windows x64 and glibc-based Linux x64.
- Typed column reads and writes, schema and metadata inspection, and explicit nested LIST/MAP schemas.
- Flat row-object and tuple APIs, plus a flat Apache Arrow record-batch/table bridge.
- AES-GCM V1 encryption with explicit keys or caller-supplied KMS clients.
- Uncompressed, Snappy, Gzip, and Zstd output.
