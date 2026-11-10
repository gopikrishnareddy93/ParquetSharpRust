# 0.1.0

## Highlights

- First stable version of ParquetSharpRust. The NuGet package ID remains `PackageTest.a74c9e2b`; the assembly and namespace are `ParquetSharpRust`.
- .NET 8, .NET 10, and .NET 11 managed assets with bundled native libraries for Windows x64 and glibc-based Linux x64.
- Typed column reads and writes, schema and metadata inspection, and explicit nested LIST/MAP schemas.
- Flat row-object and tuple APIs, plus a flat Apache Arrow record-batch/table bridge.
- AES-GCM V1 encryption with explicit keys or caller-supplied KMS clients.
- Uncompressed, Snappy, Gzip, and Zstd output.
