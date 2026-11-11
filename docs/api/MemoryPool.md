# MemoryPool

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `MemoryPool` | Type declaration (class) | ✓ | ✓ |
| `MemoryPool` | `static ParquetSharp.MemoryPool GetDefaultMemoryPool()` | ✓ | ✓ |
| `MemoryPool` | `static ParquetSharp.MemoryPool JemallocMemoryPool()` | ✓ | ✗ |
| `MemoryPool` | `static ParquetSharp.MemoryPool MimallocMemoryPool()` | ✓ | ✗ |
| `MemoryPool` | `static ParquetSharp.MemoryPool SystemMemoryPool()` | ✓ | ✓ |
| `MemoryPool` | `property string BackendName { get; }` | ✓ | ✓ |
| `MemoryPool` | `property long BytesAllocated { get; }` | ✓ | ✓ |
| `MemoryPool` | `property long MaxMemory { get; }` | ✓ | ✓ |

This facade exposes the system allocator and tracks managed buffers rented for stream copies and resizable IO buffers. The jemalloc/mimalloc factories throw `NotSupportedException`; native Rust allocations are not included in the byte counters.
