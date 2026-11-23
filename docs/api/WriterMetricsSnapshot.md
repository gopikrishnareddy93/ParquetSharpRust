# WriterMetricsSnapshot

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `ValueType` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `WriterMetricsSnapshot` | Type declaration (readonly record struct) | ✗ | ✓ |
| `WriterMetricsSnapshot` | `WriterMetricsSnapshot(long TotalRowsWritten, int RowGroupsFlushed, long TotalUncompressedBytes, long TotalCompressedBytes, long FfiWriteCalls, long ManagedStreamCallbacks, long ManagedStreamBytesWritten, TimeSpan TotalFlushDuration, long PeakEstimatedNativeMemoryBytes)` | ✗ | ✓ |
| `WriterMetricsSnapshot` | `property long FfiWriteCalls { get; init; }` | ✗ | ✓ |
| `WriterMetricsSnapshot` | `property long ManagedStreamBytesWritten { get; init; }` | ✗ | ✓ |
| `WriterMetricsSnapshot` | `property long ManagedStreamCallbacks { get; init; }` | ✗ | ✓ |
| `WriterMetricsSnapshot` | `property long PeakEstimatedNativeMemoryBytes { get; init; }` | ✗ | ✓ |
| `WriterMetricsSnapshot` | `property int RowGroupsFlushed { get; init; }` | ✗ | ✓ |
| `WriterMetricsSnapshot` | `property long TotalCompressedBytes { get; init; }` | ✗ | ✓ |
| `WriterMetricsSnapshot` | `property TimeSpan TotalFlushDuration { get; init; }` | ✗ | ✓ |
| `WriterMetricsSnapshot` | `property long TotalRowsWritten { get; init; }` | ✗ | ✓ |
| `WriterMetricsSnapshot` | `property long TotalUncompressedBytes { get; init; }` | ✗ | ✓ |
