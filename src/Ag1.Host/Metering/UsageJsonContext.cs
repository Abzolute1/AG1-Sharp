using System.Text.Json.Serialization;

namespace Ag1.Host.Metering;

/// <summary>Source-generated serialisation of <c>usage-limits.json</c>.</summary>
[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true,
    AllowDuplicateProperties = false,
    WriteIndented = true,
    MaxDepth = 8)]
[JsonSerializable(typeof(UsageLimitsFile))]
internal sealed partial class UsageJsonContext : JsonSerializerContext;
