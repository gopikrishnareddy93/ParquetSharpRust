# ParquetSharpRustTelemetry

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ParquetSharpRustTelemetry` | Type declaration (static class) | ✗ | ✓ |
| `ParquetSharpRustTelemetry` | `const string MeterName = "ParquetSharpRust"` | ✗ | ✓ |

Publishes `System.Diagnostics.Metrics` instruments under `Meter("ParquetSharpRust")`:
- `parquetsharprust.writer.rows` (`Counter<long>`, `{row}`)
- `parquetsharprust.writer.bytes.compressed` (`Counter<long>`, `By`)
- `parquetsharprust.writer.bytes.uncompressed` (`Counter<long>`, `By`)
- `parquetsharprust.writer.row_group.flush.duration` (`Histogram<double>`, `ms`)
- `parquetsharprust.reader.rows` (`Counter<long>`, `{row}`)
- `parquetsharprust.ffi.calls` (`Counter<long>`, `{call}`)
