# PageLocation

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `ValueType` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `PageLocation` | Type declaration (struct) | ✗ | ✓ |
| `PageLocation` | `PageLocation(long offset, int compressedPageSize, long firstRowIndex)` | ✗ | ✓ |
| `PageLocation` | `bool Equals(ParquetSharp.PageLocation other)` | ✗ | ✓ |
| `PageLocation` | `static bool operator ==(ParquetSharp.PageLocation left, ParquetSharp.PageLocation right)` | ✗ | ✓ |
| `PageLocation` | `static bool operator !=(ParquetSharp.PageLocation left, ParquetSharp.PageLocation right)` | ✗ | ✓ |
| `PageLocation` | `property int CompressedPageSize { get; }` | ✗ | ✓ |
| `PageLocation` | `property long FirstRowIndex { get; }` | ✗ | ✓ |
| `PageLocation` | `property long Offset { get; }` | ✗ | ✓ |
