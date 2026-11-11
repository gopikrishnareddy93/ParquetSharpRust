# IO.RandomAccessFile

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `IO.RandomAccessFile` | Type declaration (class) | ✓ | ✓ |
| `IO.RandomAccessFile` | `RandomAccessFile(Stream stream, bool leaveOpen)` | ✗ | ✓ |
| `IO.RandomAccessFile` | `RandomAccessFile(string path)` | ✗ | ✓ |
| `IO.RandomAccessFile` | `void Dispose()` | ✓ | ✓ |
| `IO.RandomAccessFile` | `int ReadAt(long position, Span<byte> destination)` | ✗ | ✓ |
| `IO.RandomAccessFile` | `property bool LeaveOpen { get; }` | ✗ | ✓ |
| `IO.RandomAccessFile` | `property long Length { get; }` | ✗ | ✓ |
| `IO.RandomAccessFile` | `property Stream Stream { get; }` | ✗ | ✓ |
