# ParquetTuningReport

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ParquetTuningReport` | Type declaration (class) | ✗ | ✓ |
| `ParquetTuningReport` | `ParquetTuningReport()` | ✗ | ✓ |
| `ParquetTuningReport` | `void ApplyTo(ParquetSharp.ReaderProperties readerProperties)` | ✗ | ✓ |
| `ParquetTuningReport` | `void ApplyTo(ParquetSharp.WriterPropertiesBuilder builder)` | ✗ | ✓ |
| `ParquetTuningReport` | `string ToCSharpBuilderCode(string builderVariableName)` | ✗ | ✓ |
| `ParquetTuningReport` | `string ToJson(bool indented)` | ✗ | ✓ |
| `ParquetTuningReport` | `property ParquetSharp.TuningGoal Goal { get; init; }` | ✗ | ✓ |
| `ParquetTuningReport` | `property IReadOnlyList<ParquetSharp.TuningRecommendation> Recommendations { get; init; }` | ✗ | ✓ |
| `ParquetTuningReport` | `property string SchemaVersion { get; init; }` | ✗ | ✓ |
