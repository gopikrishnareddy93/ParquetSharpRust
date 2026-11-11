# VariantValue

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `ValueType` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `VariantValue` | Type declaration (readonly struct) | ✗ | ✓ |
| `VariantValue` | `VariantValue(byte[] metadata, byte[] value)` | ✗ | ✓ |
| `VariantValue` | `VariantValue(ReadOnlySpan<byte> metadata, ReadOnlySpan<byte> value)` | ✗ | ✓ |
| `VariantValue` | `static ParquetSharp.Schema.GroupNode CreateSchemaNode(string name, ParquetSharp.Repetition repetition, int fieldId, sbyte specificationVersion)` | ✗ | ✓ |
| `VariantValue` | `static ParquetSharp.Schema.GroupNode CreateShreddedSchemaNode(string name, ParquetSharp.Schema.Node typedValue, ParquetSharp.Repetition repetition, int fieldId, sbyte specificationVersion)` | ✗ | ✓ |
| `VariantValue` | `static ParquetSharp.Schema.GroupNode CreateShreddedArraySchemaNode(string name, ParquetSharp.Schema.Node elementTypedValue, ParquetSharp.Repetition repetition, int fieldId, sbyte specificationVersion)` | ✗ | ✓ |
| `VariantValue` | `static ParquetSharp.Schema.GroupNode CreateObjectSchemaNode(string name, System.Collections.Generic.IReadOnlyList<ParquetSharp.Schema.Node> fields, ParquetSharp.Repetition repetition, int fieldId, sbyte specificationVersion, bool includeUnshreddedValue)` | ✗ | ✓ |
| `VariantValue` | `static ParquetSharp.Schema.GroupNode CreateObjectFieldNode(string name, ParquetSharp.Schema.Node typedValue, bool includeUnshreddedValue, int fieldId)` | ✗ | ✓ |
| `VariantValue` | `bool Equals(object obj)` | ✗ | ✓ |
| `VariantValue` | `bool Equals(ParquetSharp.VariantValue other)` | ✗ | ✓ |
| `VariantValue` | `static ParquetSharp.VariantValue FromJson(string json)` | ✗ | ✓ |
| `VariantValue` | `int GetHashCode()` | ✗ | ✓ |
| `VariantValue` | `string ToJson()` | ✗ | ✓ |
| `VariantValue` | `string ToString()` | ✗ | ✓ |
| `VariantValue` | `static bool operator ==(ParquetSharp.VariantValue left, ParquetSharp.VariantValue right)` | ✗ | ✓ |
| `VariantValue` | `static bool operator !=(ParquetSharp.VariantValue left, ParquetSharp.VariantValue right)` | ✗ | ✓ |
| `VariantValue` | `property byte[] Metadata { get; }` | ✗ | ✓ |
| `VariantValue` | `property ReadOnlyMemory<byte> MetadataMemory { get; }` | ✗ | ✓ |
| `VariantValue` | `property byte[] Value { get; }` | ✗ | ✓ |
| `VariantValue` | `property ReadOnlyMemory<byte> ValueMemory { get; }` | ✗ | ✓ |

Represents a logical Apache Parquet Variant value backed by Rust `parquet-variant`, `parquet-variant-json`, and `parquet-variant-compute`. Supports JSON conversion, binary validation, and schema helpers for both non-shredded and shredded Variant `GroupNode`s.
