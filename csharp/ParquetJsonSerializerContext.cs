using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ParquetSharpRust;

internal sealed class KmsKeyMaterialDto
{
    [JsonPropertyName("keyMaterialType")]
    public string KeyMaterialType { get; init; } = "PKMT1";

    [JsonPropertyName("internalStorage")]
    public bool InternalStorage { get; init; } = true;

    [JsonPropertyName("isFooterKey")]
    public bool IsFooterKey { get; init; }

    [JsonPropertyName("masterKeyID")]
    public string MasterKeyId { get; init; } = string.Empty;

    [JsonPropertyName("doubleWrapping")]
    public bool DoubleWrapping { get; init; }

    [JsonPropertyName("kmsInstanceID")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KmsInstanceId { get; init; }

    [JsonPropertyName("kmsInstanceURL")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KmsInstanceUrl { get; init; }

    [JsonPropertyName("wrappedDEK")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WrappedDek { get; init; }

    [JsonPropertyName("keyEncryptionKeyID")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KeyEncryptionKeyId { get; init; }

    [JsonPropertyName("wrappedKEK")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WrappedKek { get; init; }
}

internal sealed class KmsIdentityDto
{
    public string KmsInstanceId { get; init; } = string.Empty;
    public string KmsInstanceUrl { get; init; } = string.Empty;
    public string KeyAccessToken { get; init; } = string.Empty;
    public KeyValuePair<string, string>[] Custom { get; init; } = System.Array.Empty<KeyValuePair<string, string>>();
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(ParquetFileInspectionReport))]
[JsonSerializable(typeof(RowGroupDistributionSummary))]
[JsonSerializable(typeof(RowGroupSummary))]
[JsonSerializable(typeof(ColumnStatisticsSummary))]
[JsonSerializable(typeof(PageIndexInspectionSummary))]
[JsonSerializable(typeof(ColumnInspectionSummary))]
[JsonSerializable(typeof(ParquetTuningReport))]
[JsonSerializable(typeof(TuningRecommendation))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, object?>))]
[JsonSerializable(typeof(Dictionary<string, object?>))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(ulong))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(ParquetVersion))]
[JsonSerializable(typeof(PhysicalType))]
[JsonSerializable(typeof(Compression))]
[JsonSerializable(typeof(Encoding))]
[JsonSerializable(typeof(Encoding[]))]
[JsonSerializable(typeof(BoundaryOrder))]
[JsonSerializable(typeof(TuningGoal))]
[JsonSerializable(typeof(TuningSeverity))]
[JsonSerializable(typeof(TuningImpact))]
[JsonSerializable(typeof(KmsKeyMaterialDto))]
[JsonSerializable(typeof(KmsIdentityDto))]
internal sealed partial class ParquetJsonSerializerContext : JsonSerializerContext
{
    internal static ParquetJsonSerializerContext Indented { get; } = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    });

    internal static ParquetJsonSerializerContext Compact { get; } = new(new JsonSerializerOptions
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    });
}
