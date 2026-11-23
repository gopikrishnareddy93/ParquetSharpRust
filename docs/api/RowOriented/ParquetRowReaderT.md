# RowOriented.ParquetRowReader<TTuple>

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `RowOriented.ParquetRowReader<TTuple>` | Type declaration (class) | ✓ | ✓ |
| `RowOriented.ParquetRowReader<TTuple>` | `ParquetRowReader(ParquetSharp.ParquetFileReader fileReader, bool leaveOpen)` | ✗ | ✓ |
| `RowOriented.ParquetRowReader<TTuple>` | `void Close()` | ✗ | ✓ |
| `RowOriented.ParquetRowReader<TTuple>` | `void Dispose()` | ✓ | ✓ |
| `RowOriented.ParquetRowReader<TTuple>` | `ParquetSharp.ReaderMetricsSnapshot GetMetricsSnapshot()` | ✗ | ✓ |
| `RowOriented.ParquetRowReader<TTuple>` | `TTuple[] ReadRows()` | ✗ | ✓ |
| `RowOriented.ParquetRowReader<TTuple>` | `TTuple[] ReadRows(int rowGroup)` | ✓ | ✓ |
| `RowOriented.ParquetRowReader<TTuple>` | `property ParquetSharp.FileMetaData FileMetaData { get; }` | ✓ | ✓ |
| `RowOriented.ParquetRowReader<TTuple>` | `property ParquetSharp.ParquetFileReader FileReader { get; }` | ✗ | ✓ |

Row reading supports classes, structs, and flat `System.Tuple`/`System.ValueTuple` schemas with arities 1-7 and the scalar/nullable logical types supported by the flat column reader. Public instance fields and readable properties, plus non-public members annotated with `MapToColumn`, are selected and sorted by metadata token (declaring-type name breaks ties). This matches the reference's member order, which is not necessarily source declaration order across fields and properties.

Without mappings, members match file columns by position and counts must agree. With `MapToColumn`, every member must be mapped uniquely; names are case-sensitive, and reordering/projection is supported. Only selected columns are read. Missing or ambiguous column names and incompatible logical types fail at reader construction.

Rows use either writable public members with a public default constructor (or value-type initialization), or a constructor covering every mapped member. Constructor parameters must match CLR member names case-insensitively and types exactly; parameters may be reordered. A matching public constructor takes precedence over member initialization. Non-public constructors are considered only when public member initialization is unavailable and there are no public constructors of the required arity. Multiple matching constructors, readonly members without a matching constructor, indexers, write-only mapped properties, duplicate CLR names, nested/repeated columns, nested row objects, collections other than scalar `byte[]`, enums, and tuples beyond arity 7 are explicitly unsupported. Unlike the reference's positional constructor fallback, unrelated parameter names are rejected rather than risking swapped values. Getter/setter and constructor exceptions propagate.

Read requests must target a valid row-group index. `ReadRows()` buffers all row groups; each individual group and combined array must fit `Int32.MaxValue` rows.
