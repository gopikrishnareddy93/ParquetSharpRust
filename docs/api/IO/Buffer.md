# IO.Buffer

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

The pointer constructor wraps caller-owned memory: disposing the buffer does not free that memory. Buffers created by `ResizableBuffer` use managed byte-array storage; their pointer remains valid until resize or disposal.

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `IO.Buffer` | Type declaration (class) | ✓ | ✓ |
| `IO.Buffer` | `Buffer(IntPtr data, long size)` | ✓ | ✓ |
| `IO.Buffer` | `void Dispose()` | ✓ | ✓ |
| `IO.Buffer` | `byte[] ToArray()` | ✓ | ✓ |
| `IO.Buffer` | `property long Capacity { get; }` | ✓ | ✓ |
| `IO.Buffer` | `property IntPtr Data { get; }` | ✓ | ✓ |
| `IO.Buffer` | `property IntPtr MutableData { get; }` | ✓ | ✓ |
| `IO.Buffer` | `property long Size { get; }` | ✓ | ✓ |
