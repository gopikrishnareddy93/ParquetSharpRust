# LogicalWrite<TLogical, TPhysical>.Converter<TLogical, TPhysical>

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `MulticastDelegate` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `LogicalWrite<TLogical, TPhysical>.Converter<TLogical, TPhysical>` | Type declaration (delegate) | ✓ | ✓ |
| `LogicalWrite<TLogical, TPhysical>.Converter<TLogical, TPhysical>` | `Converter(object object, IntPtr method)` | ✓ | ✓ |
| `LogicalWrite<TLogical, TPhysical>.Converter<TLogical, TPhysical>` | `IAsyncResult BeginInvoke(ReadOnlySpan<TLogical> source, Span<short> defLevels, Span<TPhysical> destination, short nullLevel, AsyncCallback callback, object object)` | ✓ | ✓ |
| `LogicalWrite<TLogical, TPhysical>.Converter<TLogical, TPhysical>` | `void EndInvoke(IAsyncResult result)` | ✓ | ✓ |
| `LogicalWrite<TLogical, TPhysical>.Converter<TLogical, TPhysical>` | `void Invoke(ReadOnlySpan<TLogical> source, Span<short> defLevels, Span<TPhysical> destination, short nullLevel)` | ✓ | ✓ |
