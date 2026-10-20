# ReaderProperties

[Scope and compatibility](../compatibility-contract.md)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ReaderProperties` | Type declaration (class) | ✓ | ✓ |
| `ReaderProperties` | `ReaderProperties()` | ✗ | ✓ |
| `ReaderProperties` | `void DisableBufferedStream()` | ✓ | ✓ |
| `ReaderProperties` | `void DisablePageChecksumVerification()` | ✓ | ✓ |
| `ReaderProperties` | `void Dispose()` | ✓ | ✓ |
| `ReaderProperties` | `void EnableBufferedStream()` | ✓ | ✓ |
| `ReaderProperties` | `void EnablePageChecksumVerification()` | ✓ | ✓ |
| `ReaderProperties` | `static ParquetSharp.ReaderProperties GetDefaultReaderProperties()` | ✓ | ✓ |
| `ReaderProperties` | `void SetFooterReadSize(long size)` | ✓ | ✓ |
| `ReaderProperties` | `void SetThriftContainerSizeLimit(int size)` | ✓ | ✓ |
| `ReaderProperties` | `void SetThriftStringSizeLimit(int size)` | ✓ | ✓ |
| `ReaderProperties` | `static ParquetSharp.ReaderProperties WithMemoryPool(ParquetSharp.MemoryPool memoryPool)` | ✓ | ✓ |
| `ReaderProperties` | `property long BufferSize { get; set; }` | ✓ | ✓ |
| `ReaderProperties` | `property ParquetSharp.FileDecryptionProperties FileDecryptionProperties { get; set; }` | ✓ | ✓ |
| `ReaderProperties` | `property long FooterReadSize { get; }` | ✓ | ✓ |
| `ReaderProperties` | `property bool IsBufferedStreamEnabled { get; }` | ✓ | ✓ |
| `ReaderProperties` | `property ParquetSharp.MemoryPool MemoryPool { get; }` | ✓ | ✓ |
| `ReaderProperties` | `property bool PageChecksumVerification { get; }` | ✓ | ✓ |
| `ReaderProperties` | `property int ThriftContainerSizeLimit { get; }` | ✓ | ✓ |
| `ReaderProperties` | `property int ThriftStringSizeLimit { get; }` | ✓ | ✓ |
