# IO.BufferReader

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.IO.RandomAccessFile](RandomAccessFile.md).

This managed implementation reads directly from the supplied buffer and does not take ownership of it. `ReadAt` provides random-access reads; a read at or beyond the end returns zero.

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `IO.BufferReader` | Type declaration (class) | ✓ | ✓ |
| `IO.BufferReader` | `BufferReader(ParquetSharp.IO.Buffer buffer)` | ✓ | ✓ |
| `IO.BufferReader` | `void Dispose()` | ✗ | ✓ |
| `IO.BufferReader` | `int ReadAt(long position, Span<byte> destination)` | ✗ | ✓ |
| `IO.BufferReader` | `property long Length { get; }` | ✗ | ✓ |
