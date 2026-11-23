# GeometryLogicalType

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Inherited members: [ParquetSharp.LogicalType](LogicalType.md).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `GeometryLogicalType` | Type declaration (class) | ✗ | ✓ |
| `GeometryLogicalType` | `property string? Crs { get; }` | ✗ | ✓ |

Annotate a `BYTE_ARRAY` `PrimitiveNode` or `Column<ByteArray>` with `LogicalType.Geometry(string? crs = null)` for Parquet 2.11.0 ISO WKB geometry columns. Null or empty `crs` strings normalize to `null` (default OGC:CRS84).
