# ByteArray

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `ValueType` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ByteArray` | Type declaration (struct) | ✓ | ✓ |
| `ByteArray` | `ByteArray(IntPtr pointer, int length)` | ✓ | ✓ |
| `ByteArray` | `bool Equals(ParquetSharp.ByteArray other)` | ✓ | ✓ |
| `ByteArray` | `bool Equals(object obj)` | ✓ | ✓ |
| `ByteArray` | `int GetHashCode()` | ✓ | ✓ |
| `ByteArray` | `string ToString()` | ✓ | ✓ |
| `ByteArray` | `readonly int Length` | ✓ | ✓ |
| `ByteArray` | `readonly IntPtr Pointer` | ✓ | ✓ |
