using System.Text.Json.Serialization;

namespace Ag1.Cli.Json;

/// <summary>The source-generated serialiser of the <c>--json</c> documents (<see cref="CliJson"/>): camel case, nulls left out, one line.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, WriteIndented = false)]
[JsonSerializable(typeof(JsonDocuments.SessionList))]
[JsonSerializable(typeof(JsonDocuments.SessionRead))]
[JsonSerializable(typeof(JsonDocuments.CallResult))]
[JsonSerializable(typeof(JsonDocuments.Timeline))]
[JsonSerializable(typeof(JsonDocuments.Usage))]
[JsonSerializable(typeof(JsonDocuments.ContextExplain))]
[JsonSerializable(typeof(MemoryJson.List))]
internal sealed partial class CliJsonContext : JsonSerializerContext;
