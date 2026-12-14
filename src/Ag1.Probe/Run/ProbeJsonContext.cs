using System.Text.Json.Serialization;

namespace Ag1.Probe.Run;

/// <summary>Source-generated JSON for the probe's plan and result lines; nothing here uses reflection.</summary>
[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ProbePlan))]
[JsonSerializable(typeof(ProbeResult))]
[JsonSerializable(typeof(ManifestEntry))]
internal sealed partial class ProbeJsonContext : JsonSerializerContext;
