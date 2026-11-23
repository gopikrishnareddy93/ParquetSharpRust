# ParquetTuningAdvisor

[Scope and compatibility](../../README.md#major-differences-from-parquetsharp)

Reference: ParquetSharp NuGet 25.0.1 (.NET 8 asset). ✓ = public API present; ✗ = absent.
Declared public members only; optional defaults and nullable-reference annotations are omitted.
Ticks compare signatures, not behavior, supported values, or full generic constraints.

Framework base: `object` (framework-inherited members excluded).

| Class / type | Function or member | ParquetSharp | ParquetSharpRust |
|---|---|:---:|:---:|
| `ParquetTuningAdvisor` | Type declaration (static class) | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const string CurrentSchemaVersion = "1.0"` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const double DictionaryFallbackThreshold = 0.25` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const double HighDictionaryFallbackThreshold = 0.5` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const long LowMemoryTargetRowGroupUncompressedBytes = 16777216` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const int MaxIntegerDecimalPrecision = 18` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const long MinColumnBytesForCodecRecommendation = 4096` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const string RuleCodecSelection = "PSR_TUNE_007"` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const string RuleDecimalStorageWidth = "PSR_TUNE_004"` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const string RuleFloatingPointEncoding = "PSR_TUNE_002"` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const string RuleMonotonicOrTemporalDeltaEncoding = "PSR_TUNE_003"` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const string RulePointLookupIndexAndBloomFilter = "PSR_TUNE_006"` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const string RuleRowGroupSizing = "PSR_TUNE_005"` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const string RuleUnproductiveDictionary = "PSR_TUNE_001"` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `const long TargetRowGroupUncompressedBytes = 67108864` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `static ParquetSharp.ParquetTuningReport Analyze(ParquetSharp.FileMetaData metaData, ParquetSharp.TuningGoal goal)` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `static ParquetSharp.ParquetTuningReport Analyze(ParquetSharp.ParquetFileInspectionReport inspection, ParquetSharp.TuningGoal goal)` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `static ParquetSharp.ParquetTuningReport Analyze(ParquetSharp.ParquetFileReader reader, ParquetSharp.TuningGoal goal)` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `static ParquetSharp.ParquetTuningReport Analyze(Stream stream, ParquetSharp.TuningGoal goal, bool leaveOpen)` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `static ParquetSharp.ParquetTuningReport Analyze(string filePath, ParquetSharp.ReaderProperties readerProperties, ParquetSharp.TuningGoal goal)` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `static ParquetSharp.ParquetTuningReport Analyze(string filePath, ParquetSharp.TuningGoal goal)` | ✗ | ✓ |
| `ParquetTuningAdvisor` | `static ParquetSharp.ParquetTuningReport AnalyzeSample(Apache.Arrow.RecordBatch sampleBatch, ParquetSharp.TuningGoal goal)` | ✗ | ✓ |

Deterministic rule engine (`PSR_TUNE_001`–`PSR_TUNE_007`) that evaluates a [`ParquetFileInspectionReport`](ParquetFileInspectionReport.md) or an `Apache.Arrow.RecordBatch` sample for a target [`TuningGoal`](TuningGoal.md) and returns a [`ParquetTuningReport`](ParquetTuningReport.md) with executable `WriterPropertiesBuilder` / `ReaderProperties` actions and C# builder code snippets.
