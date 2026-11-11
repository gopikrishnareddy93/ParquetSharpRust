# IO.ResizableBuffer

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.IO.Buffer](Buffer.md).

The `MemoryPool` overload requires a non-null argument and uses managed pooled byte-array storage; it does not select a native allocator. Resize grows capacity as needed; shrinking changes the visible size without requiring capacity to shrink.

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `IO.ResizableBuffer` | Type declaration (class) | ✓ | ✓ |
| `IO.ResizableBuffer` | `ResizableBuffer(long initialSize)` | ✓ | ✓ |
| `IO.ResizableBuffer` | `ResizableBuffer(long initialSize, ParquetSharp.MemoryPool memoryPool)` | ✓ | ✓ |
| `IO.ResizableBuffer` | `void Resize(long newSize)` | ✗ | ✓ |
