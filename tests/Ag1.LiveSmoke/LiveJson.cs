using System.Text.Json.Serialization;

namespace Ag1.LiveSmoke;

/// <summary>The transcript's JSON, source-generated (design spec §10.3).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(TranscriptLine))]
internal sealed partial class LiveJson : JsonSerializerContext;
