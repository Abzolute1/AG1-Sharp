using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ag1.Host.Providers.Catalog;

/// <summary>
/// Source-generated reading of the shipped catalog (provider setup of 2026-12-03): camelCase, comments and trailing commas allowed
/// for the people who keep it, unknown and duplicate members refused, so that a misspelt one is named rather than ignored.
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
    MaxDepth = 16)]
[JsonSerializable(typeof(CatalogFile))]
[JsonSerializable(typeof(CatalogLocalFile))]
internal sealed partial class CatalogJsonContext : JsonSerializerContext;
