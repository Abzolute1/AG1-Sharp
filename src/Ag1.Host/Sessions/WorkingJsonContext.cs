using System.Text.Json.Serialization;

namespace Ag1.Host.Sessions;

/// <summary>Source-generated serialisation of <c>context-memory.json</c>.</summary>
[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true,
    AllowDuplicateProperties = false,
    WriteIndented = true,
    MaxDepth = 16)]
[JsonSerializable(typeof(WorkingSettingsFile))]
internal sealed partial class WorkingJsonContext : JsonSerializerContext;
