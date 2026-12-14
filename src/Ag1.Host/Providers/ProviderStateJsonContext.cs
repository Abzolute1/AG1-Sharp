using System.Text.Json.Serialization;

namespace Ag1.Host.Providers;

/// <summary>Source-generated serialisation of <c>provider-state.json</c>.</summary>
[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true,
    AllowDuplicateProperties = false,
    WriteIndented = true,
    MaxDepth = 16)]
[JsonSerializable(typeof(ProviderStateFile))]
internal sealed partial class ProviderStateJsonContext : JsonSerializerContext;
