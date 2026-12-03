# RowOriented.ParquetRowWriter<TTuple>

[Scope and compatibility](../../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `RowOriented.ParquetRowWriter<TTuple>` | Type declaration (class) | ✓ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `void Close()` | ✓ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `ParquetSharp.ColumnDescriptor ColumnDescriptor(int i)` | ✓ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `void Dispose()` | ✓ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `ParquetSharp.WriterMetricsSnapshot GetMetricsSnapshot()` | ✗ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `void StartNewRowGroup()` | ✓ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `void WriteRowSpan(ReadOnlySpan<TTuple> rows)` | ✓ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `void WriteRow(TTuple row)` | ✓ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `void WriteRows(IEnumerable<TTuple> rows)` | ✓ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `void WriteRows(ReadOnlySpan<TTuple> rows)` | ✗ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `property long EstimatedInProgressBytes { get; }` | ✗ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `property long EstimatedMemoryBytes { get; }` | ✗ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `property ParquetSharp.FileMetaData FileMetaData { get; }` | ✓ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `property long InProgressRows { get; }` | ✗ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `property IReadOnlyDictionary<string, string> KeyValueMetadata { get; }` | ✓ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `property ParquetSharp.SchemaDescriptor Schema { get; }` | ✓ | ✓ |
| `RowOriented.ParquetRowWriter<TTuple>` | `property ParquetSharp.WriterProperties WriterProperties { get; }` | ✓ | ✓ |

Row writing supports classes, structs, and `System.Tuple`/`System.ValueTuple` with arities 1-7 and the scalar/nullable types supported by the flat column writer. Public instance fields/readable properties and non-public members annotated with `MapToColumn` are selected in metadata-token order. Indexers, unreadable mapped properties, nested objects/tuples, unsupported scalar types, and ambiguous CLR member names are rejected before output is opened. Readonly members are writable to Parquet; reading them back requires an unambiguous constructor.

Inferred column names use `MapToColumn` or the CLR member name. Explicit `columnNames` override names but retain decimal scale annotations. Explicit `Column[]` override both names and decimal annotations; their types must match members positionally. Decimal inference requires `ParquetDecimalScale`, uses precision 29, and accepts scales 0-28.

Rows are buffered for the current row group and written column-by-column when `StartNewRowGroup`, `Close`, or `Dispose` finalizes that group, so managed memory use grows with the buffered row-group size. Null rows are rejected before appending a batch. Getter/conversion errors propagate and permanently fail the writer. `FileMetaData` is null until successful `Close`, then exposes an independent finalized native metadata snapshot without rereading output. Captured snapshots survive writer disposal; querying a disposed or failed writer throws.
