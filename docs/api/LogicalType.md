# LogicalType

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `LogicalType` | Type declaration (class) | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Bson()` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Date()` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Decimal(int precision, int scale)` | ✓ | ✓ |
| `LogicalType` | `void Dispose()` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Enum()` | ✓ | ✓ |
| `LogicalType` | `bool Equals(ParquetSharp.LogicalType other)` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType File()` | ✗ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Float16()` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.GeographyLogicalType Geography(string? crs, ParquetSharp.EdgeInterpolationAlgorithm algorithm)` | ✗ | ✓ |
| `LogicalType` | `static ParquetSharp.GeometryLogicalType Geometry(string? crs)` | ✗ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Int(int bitWidth, bool isSigned)` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Interval()` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Json()` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType List()` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Map()` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType None()` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Null()` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType String()` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Time(bool isAdjustedToUtc, ParquetSharp.TimeUnit timeUnit)` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Timestamp(bool isAdjustedToUtc, ParquetSharp.TimeUnit timeUnit)` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Timestamp(bool isAdjustedToUtc, ParquetSharp.TimeUnit timeUnit, bool forceSetConvertedType)` | ✓ | ✓ |
| `LogicalType` | `string ToString()` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Uuid()` | ✓ | ✓ |
| `LogicalType` | `static ParquetSharp.LogicalType Variant(sbyte specificationVersion)` | ✗ | ✓ |
| `LogicalType` | `property ParquetSharp.LogicalTypeEnum Type { get; }` | ✓ | ✓ |
