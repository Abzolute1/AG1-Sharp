using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ag1.Host.Providers;

/// <summary>
/// Source-generated serialisation of the provider store (audit 2026-12-02, P1): camelCase, indented for the owner who reads it,
/// comments and trailing commas allowed for the owner who edits it, unknown and duplicate members refused. No reflection, so it is
/// safe under Native AOT.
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
    MaxDepth = 16)]
[JsonSerializable(typeof(ProviderFileBody))]
[JsonSerializable(typeof(ChoicesFileBody))]
internal sealed partial class ProviderJsonContext : JsonSerializerContext;
