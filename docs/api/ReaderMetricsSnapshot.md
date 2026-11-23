# ReaderMetricsSnapshot

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `ValueType` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ReaderMetricsSnapshot` | Type declaration (readonly record struct) | ✗ | ✓ |
| `ReaderMetricsSnapshot` | `ReaderMetricsSnapshot(long TotalRowsRead, int RowGroupsRead, int ColumnsRead, long TotalUncompressedBytes, long TotalCompressedBytes, long FfiReadCalls, long ManagedStreamBytesRead, TimeSpan TotalReadDuration)` | ✗ | ✓ |
| `ReaderMetricsSnapshot` | `property int ColumnsRead { get; init; }` | ✗ | ✓ |
| `ReaderMetricsSnapshot` | `property long FfiReadCalls { get; init; }` | ✗ | ✓ |
| `ReaderMetricsSnapshot` | `property long ManagedStreamBytesRead { get; init; }` | ✗ | ✓ |
| `ReaderMetricsSnapshot` | `property int RowGroupsRead { get; init; }` | ✗ | ✓ |
| `ReaderMetricsSnapshot` | `property long TotalCompressedBytes { get; init; }` | ✗ | ✓ |
| `ReaderMetricsSnapshot` | `property TimeSpan TotalReadDuration { get; init; }` | ✗ | ✓ |
| `ReaderMetricsSnapshot` | `property long TotalRowsRead { get; init; }` | ✗ | ✓ |
| `ReaderMetricsSnapshot` | `property long TotalUncompressedBytes { get; init; }` | ✗ | ✓ |
