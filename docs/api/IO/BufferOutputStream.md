# IO.BufferOutputStream

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.IO.OutputStream](OutputStream.md).

`Finish` closes the stream for further writes and returns the written buffer. The default and memory-pool constructors use managed pooled storage; a supplied `MemoryPool` does not select a native allocator.

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `IO.BufferOutputStream` | Type declaration (class) | ✓ | ✓ |
| `IO.BufferOutputStream` | `BufferOutputStream()` | ✓ | ✓ |
| `IO.BufferOutputStream` | `BufferOutputStream(ParquetSharp.IO.ResizableBuffer resizableBuffer)` | ✓ | ✓ |
| `IO.BufferOutputStream` | `BufferOutputStream(ParquetSharp.MemoryPool memoryPool)` | ✓ | ✓ |
| `IO.BufferOutputStream` | `void Dispose()` | ✗ | ✓ |
| `IO.BufferOutputStream` | `ParquetSharp.IO.Buffer Finish()` | ✓ | ✓ |
| `IO.BufferOutputStream` | `void Flush()` | ✗ | ✓ |
| `IO.BufferOutputStream` | `void Write(byte[] buffer, int offset, int count)` | ✗ | ✓ |
| `IO.BufferOutputStream` | `void Write(ReadOnlySpan<byte> data)` | ✗ | ✓ |
