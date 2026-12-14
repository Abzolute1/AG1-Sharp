using System.Text.Json.Serialization;

namespace Ag1.Host.Sessions;

/// <summary>Source-generated serialisation of <c>session-labels.json</c> and <c>journal-retention.json</c>.</summary>
[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    RespectNullableAnnotations = true,
    AllowDuplicateProperties = false,
    WriteIndented = true,
    MaxDepth = 16)]
[JsonSerializable(typeof(SessionLabelsFile))]
[JsonSerializable(typeof(RetentionFile))]
internal sealed partial class SessionLabelsJsonContext : JsonSerializerContext;
