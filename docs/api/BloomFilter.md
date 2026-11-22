# BloomFilter

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `BloomFilter` | Type declaration (class) | ✓ | ✓ |
| `BloomFilter` | `ulong ComputeHash(ParquetSharp.ByteArray value)` | ✓ | ✓ |
| `BloomFilter` | `ulong ComputeHash(ParquetSharp.FixedLenByteArray value)` | ✓ | ✓ |
| `BloomFilter` | `ulong ComputeHash(ParquetSharp.FixedLenByteArray value, int length)` | ✗ | ✓ |
| `BloomFilter` | `ulong ComputeHash(ParquetSharp.Int96 value)` | ✓ | ✓ |
| `BloomFilter` | `ulong ComputeHash(ReadOnlySpan<byte> value)` | ✗ | ✓ |
| `BloomFilter` | `ulong ComputeHash(byte[] value)` | ✗ | ✓ |
| `BloomFilter` | `ulong ComputeHash(double value)` | ✓ | ✓ |
| `BloomFilter` | `ulong ComputeHash(float value)` | ✓ | ✓ |
| `BloomFilter` | `ulong ComputeHash(int value)` | ✓ | ✓ |
| `BloomFilter` | `ulong ComputeHash(long value)` | ✓ | ✓ |
| `BloomFilter` | `ulong ComputeHash(string value)` | ✗ | ✓ |
| `BloomFilter` | `ulong ComputeHash(uint value)` | ✓ | ✓ |
| `BloomFilter` | `ulong ComputeHash(ulong value)` | ✓ | ✓ |
| `BloomFilter` | `bool Contains(ParquetSharp.ByteArray value)` | ✗ | ✓ |
| `BloomFilter` | `bool Contains(ParquetSharp.FixedLenByteArray value)` | ✗ | ✓ |
| `BloomFilter` | `bool Contains(ParquetSharp.FixedLenByteArray value, int length)` | ✗ | ✓ |
| `BloomFilter` | `bool Contains(ParquetSharp.Int96 value)` | ✗ | ✓ |
| `BloomFilter` | `bool Contains(ReadOnlySpan<byte> value)` | ✗ | ✓ |
| `BloomFilter` | `bool Contains(byte[] value)` | ✗ | ✓ |
| `BloomFilter` | `bool Contains(double value)` | ✗ | ✓ |
| `BloomFilter` | `bool Contains(float value)` | ✗ | ✓ |
| `BloomFilter` | `bool Contains(int value)` | ✗ | ✓ |
| `BloomFilter` | `bool Contains(long value)` | ✗ | ✓ |
| `BloomFilter` | `bool Contains(string value)` | ✗ | ✓ |
| `BloomFilter` | `bool Contains(uint value)` | ✗ | ✓ |
| `BloomFilter` | `bool Contains(ulong value)` | ✗ | ✓ |
| `BloomFilter` | `bool Contains<T>(T value)` | ✗ | ✓ |
| `BloomFilter` | `void Dispose()` | ✓ | ✓ |
| `BloomFilter` | `bool FindHash(ulong hash)` | ✓ | ✓ |
| `BloomFilter` | `byte[] GetBitsetBytes()` | ✗ | ✓ |
| `BloomFilter` | `static ulong HashBytes(ParquetSharp.ByteArray value)` | ✗ | ✓ |
| `BloomFilter` | `static ulong HashBytes(ParquetSharp.FixedLenByteArray value, int length)` | ✗ | ✓ |
| `BloomFilter` | `static ulong HashBytes(ParquetSharp.Int96 value)` | ✗ | ✓ |
| `BloomFilter` | `static ulong HashBytes(ReadOnlySpan<byte> value)` | ✗ | ✓ |
| `BloomFilter` | `static ulong HashBytes(byte[] value)` | ✗ | ✓ |
| `BloomFilter` | `static ulong HashBytes(double value)` | ✗ | ✓ |
| `BloomFilter` | `static ulong HashBytes(float value)` | ✗ | ✓ |
| `BloomFilter` | `static ulong HashBytes(int value)` | ✗ | ✓ |
| `BloomFilter` | `static ulong HashBytes(long value)` | ✗ | ✓ |
| `BloomFilter` | `static ulong HashBytes(string value)` | ✗ | ✓ |
| `BloomFilter` | `static ulong HashBytes(uint value)` | ✗ | ✓ |
| `BloomFilter` | `static ulong HashBytes(ulong value)` | ✗ | ✓ |
| `BloomFilter` | `property int BlockCount { get; }` | ✗ | ✓ |
| `BloomFilter` | `property int ByteSize { get; }` | ✗ | ✓ |
