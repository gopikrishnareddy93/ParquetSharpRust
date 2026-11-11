# TimeSpanNanos

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `ValueType` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `TimeSpanNanos` | Type declaration (struct) | ✓ | ✓ |
| `TimeSpanNanos` | `TimeSpanNanos(long ticks)` | ✓ | ✓ |
| `TimeSpanNanos` | `TimeSpanNanos(TimeSpan timeSpan)` | ✓ | ✓ |
| `TimeSpanNanos` | `bool Equals(ParquetSharp.TimeSpanNanos other)` | ✓ | ✓ |
| `TimeSpanNanos` | `bool Equals(object obj)` | ✗ | ✓ |
| `TimeSpanNanos` | `int GetHashCode()` | ✗ | ✓ |
| `TimeSpanNanos` | `string ToString()` | ✓ | ✓ |
| `TimeSpanNanos` | `readonly long Ticks` | ✓ | ✓ |
| `TimeSpanNanos` | `property TimeSpan TimeSpan { get; }` | ✓ | ✓ |

Logical IO stores the exact signed INT64 nanosecond count under a NANOS time
annotation, including nullable batches. No range normalization or conversion to
microseconds is performed. Raw `long` overrides preserve the count.
`DateTime`, `TimeSpan`, `TimeOnly`, and `DateTimeNanos` logical targets and
non-NANOS annotations are rejected. `TimeAsTimeOnly` does not change inferred
NANOS types.

The explicit `TimeSpan` property truncates toward zero to 100 ns .NET ticks,
matching the reference wrapper. Construction from `TimeSpan` is checked for
overflow; neither operation changes raw nanosecond IO semantics.
