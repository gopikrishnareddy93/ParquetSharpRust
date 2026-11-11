# Arrow.ArrowReaderProperties

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Behavior and supported values: [Arrow bridge](README.md).

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Arrow.ArrowReaderProperties` | Type declaration (class) | ✓ | ✓ |
| `Arrow.ArrowReaderProperties` | `ArrowReaderProperties()` | ✗ | ✓ |
| `Arrow.ArrowReaderProperties` | `void Dispose()` | ✓ | ✓ |
| `Arrow.ArrowReaderProperties` | `static ParquetSharp.Arrow.ArrowReaderProperties GetDefault()` | ✓ | ✓ |
| `Arrow.ArrowReaderProperties` | `bool GetReadDictionary(int columnIndex)` | ✓ | ✓ |
| `Arrow.ArrowReaderProperties` | `void SetReadDictionary(int columnIndex, bool readDictionary)` | ✓ | ✓ |
| `Arrow.ArrowReaderProperties` | `property bool ArrowExtensionEnabled { get; set; }` | ✓ | ✓ |
| `Arrow.ArrowReaderProperties` | `property long BatchSize { get; set; }` | ✓ | ✓ |
| `Arrow.ArrowReaderProperties` | `property Apache.Arrow.Types.ArrowTypeId BinaryType { get; set; }` | ✓ | ✓ |
| `Arrow.ArrowReaderProperties` | `property ParquetSharp.CacheOptions CacheOptions { get; set; }` | ✓ | ✓ |
| `Arrow.ArrowReaderProperties` | `property Apache.Arrow.Types.TimeUnit CoerceInt96TimestampUnit { get; set; }` | ✓ | ✓ |
| `Arrow.ArrowReaderProperties` | `property Apache.Arrow.Types.ArrowTypeId ListType { get; set; }` | ✓ | ✓ |
| `Arrow.ArrowReaderProperties` | `property bool PreBuffer { get; set; }` | ✓ | ✓ |
| `Arrow.ArrowReaderProperties` | `property bool UseThreads { get; set; }` | ✓ | ✓ |

`BatchSize` (default 65,536), `BinaryType` (`Binary`, `LargeBinary`, `BinaryView`, `String`, `LargeString`, `StringView`), `ListType` (`List`, `LargeList`), `CoerceInt96TimestampUnit` (`Second`, `Millisecond`, `Microsecond`, `Nanosecond`), `ArrowExtensionEnabled`, `GetReadDictionary`/`SetReadDictionary`, `UseThreads`, `PreBuffer`, and `CacheOptions` are all supported and snapshotted when `Arrow.FileReader` is constructed.
