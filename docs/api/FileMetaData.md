# FileMetaData

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `FileMetaData` | Type declaration (class) | ✓ | ✓ |
| `FileMetaData` | `void Dispose()` | ✓ | ✓ |
| `FileMetaData` | `bool Equals(ParquetSharp.FileMetaData other)` | ✓ | ✓ |
| `FileMetaData` | `ParquetSharp.ParquetFileInspectionReport Inspect(ParquetSharp.ParquetInspectionOptions? options)` | ✗ | ✓ |
| `FileMetaData` | `property string CreatedBy { get; }` | ✓ | ✓ |
| `FileMetaData` | `property IReadOnlyDictionary<string, string> KeyValueMetadata { get; }` | ✓ | ✓ |
| `FileMetaData` | `property int NumColumns { get; }` | ✓ | ✓ |
| `FileMetaData` | `property int NumRowGroups { get; }` | ✓ | ✓ |
| `FileMetaData` | `property long NumRows { get; }` | ✓ | ✓ |
| `FileMetaData` | `property int NumSchemaElements { get; }` | ✓ | ✓ |
| `FileMetaData` | `ParquetSharp.RowGroupMetaData RowGroup(int i)` | ✓ | ✓ |
| `FileMetaData` | `property ParquetSharp.SchemaDescriptor Schema { get; }` | ✓ | ✓ |
| `FileMetaData` | `property int Size { get; }` | ✓ | ✓ |
| `FileMetaData` | `property ParquetSharp.ParquetVersion Version { get; }` | ✓ | ✓ |
| `FileMetaData` | `property ParquetSharp.ApplicationVersion WriterVersion { get; }` | ✓ | ✓ |
