# ReaderProperties

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ReaderProperties` | Type declaration (class) | ✓ | ✓ |
| `ReaderProperties` | `ReaderProperties()` | ✗ | ✓ |
| `ReaderProperties` | `void DisableBufferedStream()` | ✓ | ✗ |
| `ReaderProperties` | `void DisablePageChecksumVerification()` | ✓ | ✓ |
| `ReaderProperties` | `void Dispose()` | ✓ | ✓ |
| `ReaderProperties` | `void EnableBufferedStream()` | ✓ | ✗ |
| `ReaderProperties` | `void EnablePageChecksumVerification()` | ✓ | ✓ |
| `ReaderProperties` | `static ParquetSharp.ReaderProperties GetDefaultReaderProperties()` | ✓ | ✓ |
| `ReaderProperties` | `void SetFooterReadSize(long size)` | ✓ | ✓ |
| `ReaderProperties` | `void SetThriftContainerSizeLimit(int size)` | ✓ | ✓ |
| `ReaderProperties` | `void SetThriftStringSizeLimit(int size)` | ✓ | ✓ |
| `ReaderProperties` | `static ParquetSharp.ReaderProperties WithMemoryPool(ParquetSharp.MemoryPool memoryPool)` | ✓ | ✓ |
| `ReaderProperties` | `property long BufferSize { get; set; }` | ✓ | ✓ |
| `ReaderProperties` | `property ParquetSharp.FileDecryptionProperties FileDecryptionProperties { get; set; }` | ✓ | ✓ |
| `ReaderProperties` | `property long FooterReadSize { get; }` | ✓ | ✓ |
| `ReaderProperties` | `property bool IsBufferedStreamEnabled { get; }` | ✓ | ✗ |
| `ReaderProperties` | `property ParquetSharp.MemoryPool MemoryPool { get; }` | ✓ | ✓ |
| `ReaderProperties` | `property bool PageChecksumVerification { get; }` | ✓ | ✓ |
| `ReaderProperties` | `property int ThriftContainerSizeLimit { get; }` | ✓ | ✓ |
| `ReaderProperties` | `property int ThriftStringSizeLimit { get; }` | ✓ | ✓ |

`BufferSize`, `MemoryPool`, `FileDecryptionProperties`, and `PageChecksumVerification` (`EnablePageChecksumVerification` / `DisablePageChecksumVerification`) are used by `ParquetFileReader` (and `Arrow.FileReader` / `ParquetRowReader`) when buffering streams or `RandomAccessFile` inputs, decrypting metadata, columns, and Variants, and verifying page CRC32 checksums on read. Arrow batch reads cache successful checks per row-group column for the lifetime of the reader, avoiding repeated verification when a row group is returned in multiple batches.

`FooterReadSize` (65,536) reports its default or configured value when customized via `SetFooterReadSize`. `ThriftContainerSizeLimit` (1,000,000) and `ThriftStringSizeLimit` (100,000,000) are enforced when reading metadata, including custom Thrift parsing; `SetThriftContainerSizeLimit` and `SetThriftStringSizeLimit` configure them before opening a reader. Limits are positive; exceeding a limit reports a managed `ArgumentException`. `EnableBufferedStream`/`DisableBufferedStream` toggle the managed `IsBufferedStreamEnabled` property.
