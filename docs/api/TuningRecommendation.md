# TuningRecommendation

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `TuningRecommendation` | Type declaration (class) | ✗ | ✓ |
| `TuningRecommendation` | `TuningRecommendation()` | ✗ | ✓ |
| `TuningRecommendation` | `property string Code { get; init; }` | ✗ | ✓ |
| `TuningRecommendation` | `property ParquetSharp.TuningGoal Goal { get; init; }` | ✗ | ✓ |
| `TuningRecommendation` | `property ParquetSharp.TuningImpact Impact { get; init; }` | ✗ | ✓ |
| `TuningRecommendation` | `property IReadOnlyDictionary<string, object?> ObservedEvidence { get; init; }` | ✗ | ✓ |
| `TuningRecommendation` | `property string Rationale { get; init; }` | ✗ | ✓ |
| `TuningRecommendation` | `property Action<ParquetSharp.ReaderProperties>? ReaderPropertiesAction { get; init; }` | ✗ | ✓ |
| `TuningRecommendation` | `property ParquetSharp.TuningSeverity Severity { get; init; }` | ✗ | ✓ |
| `TuningRecommendation` | `property IReadOnlyList<string> SuggestedBuilderCalls { get; init; }` | ✗ | ✓ |
| `TuningRecommendation` | `property IReadOnlyList<string> SuggestedReaderBuilderCalls { get; init; }` | ✗ | ✓ |
| `TuningRecommendation` | `property string? TargetColumn { get; init; }` | ✗ | ✓ |
| `TuningRecommendation` | `property string Title { get; init; }` | ✗ | ✓ |
| `TuningRecommendation` | `property Action<ParquetSharp.WriterPropertiesBuilder>? WriterBuilderAction { get; init; }` | ✗ | ✓ |
