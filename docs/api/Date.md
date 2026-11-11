# Date

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `ValueType` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Date` | Type declaration (struct) | ✓ | ✓ |
| `Date` | `Date(DateTime dateTime)` | ✓ | ✓ |
| `Date` | `Date(int days)` | ✓ | ✓ |
| `Date` | `Date(int year, int month, int day)` | ✓ | ✓ |
| `Date` | `ParquetSharp.Date AddDays(int days)` | ✓ | ✓ |
| `Date` | `int CompareTo(ParquetSharp.Date other)` | ✓ | ✓ |
| `Date` | `int CompareTo(object obj)` | ✓ | ✓ |
| `Date` | `bool Equals(ParquetSharp.Date other)` | ✓ | ✓ |
| `Date` | `bool Equals(object obj)` | ✓ | ✓ |
| `Date` | `int GetHashCode()` | ✓ | ✓ |
| `Date` | `string ToString()` | ✓ | ✓ |
| `Date` | `readonly int Days` | ✓ | ✓ |
| `Date` | `static bool op_Equality(ParquetSharp.Date left, ParquetSharp.Date right)` | ✗ | ✓ |
| `Date` | `static bool op_GreaterThanOrEqual(ParquetSharp.Date left, ParquetSharp.Date right)` | ✗ | ✓ |
| `Date` | `static bool op_GreaterThan(ParquetSharp.Date left, ParquetSharp.Date right)` | ✗ | ✓ |
| `Date` | `static bool op_Inequality(ParquetSharp.Date left, ParquetSharp.Date right)` | ✗ | ✓ |
| `Date` | `static bool op_LessThanOrEqual(ParquetSharp.Date left, ParquetSharp.Date right)` | ✗ | ✓ |
| `Date` | `static bool op_LessThan(ParquetSharp.Date left, ParquetSharp.Date right)` | ✗ | ✓ |
| `Date` | `property DateTime DateTime { get; }` | ✓ | ✓ |
