# LogicalRead<TLogical, TPhysical>.DirectReader<TLogical, TPhysical>

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `MulticastDelegate` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `LogicalRead<TLogical, TPhysical>.DirectReader<TLogical, TPhysical>` | Type declaration (delegate) | ✓ | ✓ |
| `LogicalRead<TLogical, TPhysical>.DirectReader<TLogical, TPhysical>` | `DirectReader(object object, IntPtr method)` | ✓ | ✓ |
| `LogicalRead<TLogical, TPhysical>.DirectReader<TLogical, TPhysical>` | `IAsyncResult BeginInvoke(ParquetSharp.ColumnReader<TPhysical> columnReader, Span<TLogical> destination, AsyncCallback callback, object object)` | ✓ | ✓ |
| `LogicalRead<TLogical, TPhysical>.DirectReader<TLogical, TPhysical>` | `long EndInvoke(IAsyncResult result)` | ✓ | ✓ |
| `LogicalRead<TLogical, TPhysical>.DirectReader<TLogical, TPhysical>` | `long Invoke(ParquetSharp.ColumnReader<TPhysical> columnReader, Span<TLogical> destination)` | ✓ | ✓ |
