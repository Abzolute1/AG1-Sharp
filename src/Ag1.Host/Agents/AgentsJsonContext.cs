using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ag1.Host.Agents;

/// <summary>
/// Source-generated serialisation of <c>agents.json</c> (parallel subagents of 2026-12-03): camelCase, indented for the owner who
/// reads it, unknown and duplicate members refused. No reflection, so it is safe under Native AOT.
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
[JsonSerializable(typeof(AgentsFileBody))]
internal sealed partial class AgentsJsonContext : JsonSerializerContext;
