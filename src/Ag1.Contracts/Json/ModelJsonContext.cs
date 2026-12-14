using System.Text.Json.Serialization;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;

namespace Ag1.Contracts.Json;

/// <summary>
/// Source-generated JSON for the model contract. The discriminator of a message, block or event may stand
/// anywhere in its object: canonical JSON orders members by name, so it rarely stands first.
/// </summary>
[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    AllowDuplicateProperties = false,
    AllowOutOfOrderMetadataProperties = true,
    MaxDepth = 64,
    Converters =
    [
        typeof(EnumNameJsonConverter<ModelEffort>),
        typeof(EnumNameJsonConverter<StopReason>),
        typeof(EnumNameJsonConverter<ErrorClass>),
        typeof(Sha256DigestJsonConverter),
    ])]
[JsonSerializable(typeof(ModelRequest))]
[JsonSerializable(typeof(ModelMessage))]
[JsonSerializable(typeof(ModelEvent))]
[JsonSerializable(typeof(IReadOnlyList<ModelEvent>))]
[JsonSerializable(typeof(IReadOnlyList<ToolDefinition>))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(TranscriptHeader))]
[JsonSerializable(typeof(TranscriptEntry))]
internal sealed partial class ModelJsonContext : JsonSerializerContext;
