# LogicalRead<TLogical, TPhysical>.Converter<TLogical, TPhysical>

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `MulticastDelegate` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `LogicalRead<TLogical, TPhysical>.Converter<TLogical, TPhysical>` | Type declaration (delegate) | ✓ | ✓ |
| `LogicalRead<TLogical, TPhysical>.Converter<TLogical, TPhysical>` | `Converter(object object, IntPtr method)` | ✓ | ✓ |
| `LogicalRead<TLogical, TPhysical>.Converter<TLogical, TPhysical>` | `IAsyncResult BeginInvoke(ReadOnlySpan<TPhysical> source, ReadOnlySpan<short> defLevels, Span<TLogical> destination, short definedLevel, AsyncCallback callback, object object)` | ✓ | ✓ |
| `LogicalRead<TLogical, TPhysical>.Converter<TLogical, TPhysical>` | `void EndInvoke(IAsyncResult result)` | ✓ | ✓ |
| `LogicalRead<TLogical, TPhysical>.Converter<TLogical, TPhysical>` | `void Invoke(ReadOnlySpan<TPhysical> source, ReadOnlySpan<short> defLevels, Span<TLogical> destination, short definedLevel)` | ✓ | ✓ |
