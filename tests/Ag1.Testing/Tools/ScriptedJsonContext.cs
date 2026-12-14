using System.Text.Json.Serialization;

namespace Ag1.Testing.Tools;

/// <summary>Source-generated JSON for the scripted tool host's own result data.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FileData))]
[JsonSerializable(typeof(RunData))]
[JsonSerializable(typeof(DetectData))]
[JsonSerializable(typeof(VerifyFileData))]
internal sealed partial class ScriptedJsonContext : JsonSerializerContext;
