# Nested<T>

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `ValueType` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Nested<T>` | Type declaration (struct) | ✓ | ✓ |
| `Nested<T>` | `Nested(T value)` | ✓ | ✓ |
| `Nested<T>` | `readonly T Value` | ✓ | ✓ |

## Value semantics

With an explicit `Schema.GroupNode` schema, required and optional unannotated
groups support logical reading and writing. Use one `Nested<T>` wrapper for
every unannotated group between the root and the leaf. An optional group is
represented by `Nested<T>?`, not by making only its leaf nullable:

```csharp
Nested<int?>? absentGroup = null;
Nested<int?>? presentGroupWithNullLeaf = new Nested<int?>(null);
Nested<int?>? presentGroupWithValue = new Nested<int?>(42);

column.LogicalWriter<Nested<int?>?>().WriteBatch(new[]
{
    absentGroup, presentGroupWithNullLeaf, presentGroupWithValue
});
```

These three states have distinct definition levels and round-trip independently.
`LogicalReader(useNesting: true)` and descriptor visitors infer the same nested
types. Without nesting, optional parents and null leaves collapse to the same
nullable scalar; use nesting whenever that distinction matters. Optional-group
writes require the nested element type, matching ParquetSharp's writer contract,
and the untyped writer infers it. Existing flattened required-group writes remain
supported.

Canonical three-level `LIST` and `MAP` groups support logical arrays, including
null versus empty collections, nullable elements, lists of optional structs,
and nested lists. Collection wrappers and their middle repeated groups do not
introduce `Nested<T>` wrappers. For example:

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `Nested<T>` | Type declaration (struct) | ✓ | ✓ |
| `Nested<T>` | `Nested(T value)` | ✓ | ✓ |
| `Nested<T>` | `readonly T Value` | ✓ | ✓ |

MAP leaves are written independently, as in ParquetSharp's column APIs. Callers
must supply matching collection lengths, null/empty states, and shared parent
presence across sibling leaves. This is not a dictionary or row-object mapper.
Build collections with explicit annotated schema nodes; `Column<T[]>` shorthand
schema inference is not implemented.

Logical batch sizes count top-level rows, not repeated entries. Reads, enumeration,
and `Skip` preserve row boundaries. Physical batch APIs expose definition and
repetition levels; physical writes must start at a row boundary, with one level
pair per entry and compacted physical values only for fully defined entries.
Spaced physical writes of repeated columns are rejected.

Optional scalar groups also support selective encryption, full leaf paths,
field IDs, per-column policies, and exact fixed-width decimal storage. Encrypted
repeated columns, legacy two-level lists/repeated primitive leaves, bare repeated
groups, and malformed LIST/MAP shapes are explicitly rejected for values rather
than silently flattened. Their external metadata can still be inspected.
