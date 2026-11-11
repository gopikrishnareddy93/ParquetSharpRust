# DefaultWriterProperties

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `DefaultWriterProperties` | Type declaration (class) | ✓ | ✓ |
| `DefaultWriterProperties` | `property ParquetSharp.Compression? Compression { get; set; }` | ✓ | ✓ |
| `DefaultWriterProperties` | `property int? CompressionLevel { get; set; }` | ✓ | ✓ |
| `DefaultWriterProperties` | `property string CreatedBy { get; set; }` | ✓ | ✓ |
| `DefaultWriterProperties` | `property long? DataPagesize { get; set; }` | ✓ | ✓ |
| `DefaultWriterProperties` | `property long? DictionaryPagesizeLimit { get; set; }` | ✓ | ✓ |
| `DefaultWriterProperties` | `property bool? EnableDictionary { get; set; }` | ✓ | ✓ |
| `DefaultWriterProperties` | `property bool? EnableStatistics { get; set; }` | ✓ | ✓ |
| `DefaultWriterProperties` | `property ParquetSharp.Encoding? Encoding { get; set; }` | ✓ | ✓ |
| `DefaultWriterProperties` | `property long? MaxRowGroupLength { get; set; }` | ✓ | ✓ |
| `DefaultWriterProperties` | `property bool? PageChecksumEnabled { get; set; }` | ✓ | ✗ |
| `DefaultWriterProperties` | `property ParquetSharp.ParquetVersion? Version { get; set; }` | ✓ | ✓ |
| `DefaultWriterProperties` | `property long? WriteBatchSize { get; set; }` | ✓ | ✓ |
| `DefaultWriterProperties` | `property bool? WritePageIndex { get; set; }` | ✓ | ✓ |

Non-null values initialize new `WriterPropertiesBuilder()` instances (`WriterProperties.GetDefaultWriterProperties()` returns the baseline defaults without applying `DefaultWriterProperties`). Setting `PageChecksumEnabled = true` causes `new WriterPropertiesBuilder()` to throw `NotSupportedException` because the Rust writer does not emit page checksums.
