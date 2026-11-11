# ByteArrayReaderCache<TPhysical, TLogical>

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ByteArrayReaderCache<TPhysical, TLogical>` | Type declaration (class) | ✓ | ✓ |
| `ByteArrayReaderCache<TPhysical, TLogical>` | `ByteArrayReaderCache(ParquetSharp.ColumnChunkMetaData columnChunkMetaData)` | ✓ | ✓ |
| `ByteArrayReaderCache<TPhysical, TLogical>` | `TLogical Add(TPhysical physical, TLogical logical)` | ✓ | ✓ |
| `ByteArrayReaderCache<TPhysical, TLogical>` | `void Clear()` | ✓ | ✓ |
| `ByteArrayReaderCache<TPhysical, TLogical>` | `byte[] GetScratchBuffer(int minLength)` | ✓ | ✓ |
| `ByteArrayReaderCache<TPhysical, TLogical>` | `bool TryGetValue(TPhysical physical, out TLogical logical)` | ✓ | ✓ |
| `ByteArrayReaderCache<TPhysical, TLogical>` | `property bool IsUsable { get; }` | ✓ | ✓ |
