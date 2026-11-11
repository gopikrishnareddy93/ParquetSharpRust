# DateTimeNanos

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `ValueType` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `DateTimeNanos` | Type declaration (struct) | ✓ | ✓ |
| `DateTimeNanos` | `DateTimeNanos(DateTime dateTime)` | ✓ | ✓ |
| `DateTimeNanos` | `DateTimeNanos(long ticks)` | ✓ | ✓ |
| `DateTimeNanos` | `int CompareTo(ParquetSharp.DateTimeNanos other)` | ✓ | ✓ |
| `DateTimeNanos` | `int CompareTo(object obj)` | ✓ | ✓ |
| `DateTimeNanos` | `bool Equals(ParquetSharp.DateTimeNanos other)` | ✓ | ✓ |
| `DateTimeNanos` | `bool Equals(object obj)` | ✓ | ✓ |
| `DateTimeNanos` | `static ParquetSharp.DateTimeNanos FromDotnetTicks(long dotnetTicks)` | ✓ | ✓ |
| `DateTimeNanos` | `int GetHashCode()` | ✓ | ✓ |
| `DateTimeNanos` | `string ToString()` | ✓ | ✓ |
| `DateTimeNanos` | `string ToString(string format, IFormatProvider formatProvider)` | ✓ | ✓ |
| `DateTimeNanos` | `static readonly DateTime MaxDateTimeValue` | ✓ | ✓ |
| `DateTimeNanos` | `static readonly DateTime MinDateTimeValue` | ✓ | ✓ |
| `DateTimeNanos` | `readonly long Ticks` | ✓ | ✓ |
| `DateTimeNanos` | `static bool op_Equality(ParquetSharp.DateTimeNanos left, ParquetSharp.DateTimeNanos right)` | ✓ | ✓ |
| `DateTimeNanos` | `static bool op_GreaterThanOrEqual(ParquetSharp.DateTimeNanos left, ParquetSharp.DateTimeNanos right)` | ✓ | ✓ |
| `DateTimeNanos` | `static bool op_GreaterThan(ParquetSharp.DateTimeNanos left, ParquetSharp.DateTimeNanos right)` | ✓ | ✓ |
| `DateTimeNanos` | `static bool op_Inequality(ParquetSharp.DateTimeNanos left, ParquetSharp.DateTimeNanos right)` | ✓ | ✓ |
| `DateTimeNanos` | `static bool op_LessThanOrEqual(ParquetSharp.DateTimeNanos left, ParquetSharp.DateTimeNanos right)` | ✓ | ✓ |
| `DateTimeNanos` | `static bool op_LessThan(ParquetSharp.DateTimeNanos left, ParquetSharp.DateTimeNanos right)` | ✓ | ✓ |
| `DateTimeNanos` | `property DateTime DateTime { get; }` | ✓ | ✓ |

Logical IO uses signed INT64 nanoseconds since the Unix epoch without rounding,
including negative values and the full `long` range. Nullable columns preserve
nulls. The default timestamp annotation is UTC-adjusted NANOS; explicit NANOS
annotations may select either adjusted flag. `long` overrides expose the raw
physical count. `DateTime`, `TimeSpan`, `TimeOnly`, and `TimeSpanNanos` targets
are rejected rather than implicitly dropping precision or reinterpreting units.
Non-NANOS annotations on this wrapper are rejected.

The explicit `DateTime` property retains reference-compatible truncation toward
zero to 100 ns .NET ticks; it does not change the stored nanoseconds. Construction
from .NET ticks uses checked multiplication and rejects overflow.
