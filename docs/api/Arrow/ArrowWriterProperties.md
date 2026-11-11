# Arrow.ArrowWriterProperties

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Behavior and supported values: [Arrow bridge](README.md).

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Arrow.ArrowWriterProperties` | Type declaration (class) | ✓ | ✓ |
| `Arrow.ArrowWriterProperties` | `void Dispose()` | ✓ | ✓ |
| `Arrow.ArrowWriterProperties` | `static ParquetSharp.Arrow.ArrowWriterProperties GetDefault()` | ✓ | ✓ |
| `Arrow.ArrowWriterProperties` | `property bool CoerceTimestampsEnabled { get; }` | ✓ | ✓ |
| `Arrow.ArrowWriterProperties` | `property Apache.Arrow.Types.TimeUnit CoerceTimestampsUnit { get; }` | ✓ | ✓ |
| `Arrow.ArrowWriterProperties` | `property bool CompliantNestedTypes { get; }` | ✓ | ✓ |
| `Arrow.ArrowWriterProperties` | `property ParquetSharp.Arrow.ArrowWriterProperties.WriterEngineVersion EngineVersion { get; }` | ✓ | ✓ |
| `Arrow.ArrowWriterProperties` | `property bool StoreSchema { get; }` | ✓ | ✓ |
| `Arrow.ArrowWriterProperties` | `property bool TruncatedTimestampsAllowed { get; }` | ✓ | ✓ |
| `Arrow.ArrowWriterProperties` | `property bool UseThreads { get; }` | ✓ | ✓ |

`StoreSchema`, `CoerceTimestampsEnabled`, `CoerceTimestampsUnit`, `TruncatedTimestampsAllowed`, `CompliantNestedTypes`, `EngineVersion`, and `UseThreads` are all supported and snapshotted when `ArrowWriterPropertiesBuilder.Build()` is called.
