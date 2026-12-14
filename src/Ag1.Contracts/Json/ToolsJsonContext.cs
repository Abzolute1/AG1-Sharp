using System.Text.Json.Serialization;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;

namespace Ag1.Contracts.Json;

/// <summary>
/// Source-generated JSON for tool data: the catalog and receipts. Every member is always written, so a catalog
/// entry cannot lose a field by its value being a default.
/// </summary>
[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    AllowDuplicateProperties = false,
    MaxDepth = 64,
    Converters =
    [
        typeof(Sha256DigestJsonConverter),
        typeof(EnumNameJsonConverter<EffectCertainty>),
        typeof(EnumNameJsonConverter<ErrorClass>),
        typeof(EnumNameJsonConverter<ToolEffect>),
        typeof(EnumNameJsonConverter<ContainmentTier>),
        typeof(EnumNameJsonConverter<DurableState>),
        typeof(EnumNameJsonConverter<GoalPhase>),
    ])]
[JsonSerializable(typeof(ToolReceipt))]
[JsonSerializable(typeof(IReadOnlyList<ToolCatalogEntry>))]
internal sealed partial class ToolsJsonContext : JsonSerializerContext;
