using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ag1.Host.Web;

/// <summary>
/// Source-generated serialisation of <c>web-search.json</c>: camelCase, indented for the owner who reads it, unknown and duplicate
/// members refused. No reflection.
/// </summary>
[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    AllowDuplicateProperties = false,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    WriteIndented = true,
    MaxDepth = 8)]
[JsonSerializable(typeof(WebSettingsFile))]
internal sealed partial class WebSettingsJsonContext : JsonSerializerContext;
