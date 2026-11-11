# Arrow.ArrowWriterPropertiesBuilder

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Behavior and supported values: [Arrow bridge](README.md).

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Arrow.ArrowWriterPropertiesBuilder` | Type declaration (class) | ✓ | ✓ |
| `Arrow.ArrowWriterPropertiesBuilder` | `ArrowWriterPropertiesBuilder()` | ✓ | ✓ |
| `Arrow.ArrowWriterPropertiesBuilder` | `ParquetSharp.Arrow.ArrowWriterPropertiesBuilder AllowTruncatedTimestamps()` | ✓ | ✓ |
| `Arrow.ArrowWriterPropertiesBuilder` | `ParquetSharp.Arrow.ArrowWriterProperties Build()` | ✓ | ✓ |
| `Arrow.ArrowWriterPropertiesBuilder` | `ParquetSharp.Arrow.ArrowWriterPropertiesBuilder CoerceTimestamps(Apache.Arrow.Types.TimeUnit unit)` | ✓ | ✓ |
| `Arrow.ArrowWriterPropertiesBuilder` | `ParquetSharp.Arrow.ArrowWriterPropertiesBuilder DisableCompliantNestedTypes()` | ✓ | ✓ |
| `Arrow.ArrowWriterPropertiesBuilder` | `ParquetSharp.Arrow.ArrowWriterPropertiesBuilder DisallowTruncatedTimestamps()` | ✓ | ✓ |
| `Arrow.ArrowWriterPropertiesBuilder` | `void Dispose()` | ✓ | ✓ |
| `Arrow.ArrowWriterPropertiesBuilder` | `ParquetSharp.Arrow.ArrowWriterPropertiesBuilder EnableCompliantNestedTypes()` | ✓ | ✓ |
| `Arrow.ArrowWriterPropertiesBuilder` | `ParquetSharp.Arrow.ArrowWriterPropertiesBuilder EngineVersion(ParquetSharp.Arrow.ArrowWriterProperties.WriterEngineVersion version)` | ✓ | ✓ |
| `Arrow.ArrowWriterPropertiesBuilder` | `ParquetSharp.Arrow.ArrowWriterPropertiesBuilder StoreSchema()` | ✓ | ✓ |
| `Arrow.ArrowWriterPropertiesBuilder` | `ParquetSharp.Arrow.ArrowWriterPropertiesBuilder UseThreads(bool useThreads)` | ✓ | ✓ |

All builder methods (`StoreSchema()`, `CoerceTimestamps(TimeUnit)` for `Second`, `Millisecond`, `Microsecond`, and `Nanosecond`, `AllowTruncatedTimestamps()`/`DisallowTruncatedTimestamps()`, `EnableCompliantNestedTypes()`/`DisableCompliantNestedTypes()`, `EngineVersion(V1 | V2)`, and `UseThreads(bool)`) are supported.
