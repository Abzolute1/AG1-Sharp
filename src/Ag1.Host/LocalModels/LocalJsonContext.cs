using System.Text.Json.Serialization;
using Ag1.Host.LocalModels.Library;

namespace Ag1.Host.LocalModels;

/// <summary>Source-generated serialisation of the Host's local-model files and of the data files it ships.</summary>
[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true,
    AllowDuplicateProperties = false,
    WriteIndented = true,
    MaxDepth = 16)]
[JsonSerializable(typeof(LibraryFile))]
[JsonSerializable(typeof(Backends.BackendsFile))]
[JsonSerializable(typeof(Backends.BackendMarker))]
[JsonSerializable(typeof(Downloads.DownloadsFile))]
[JsonSerializable(typeof(Sources.LlamaReleasesFile))]
[JsonSerializable(typeof(Sources.HfCatalogFile))]
internal sealed partial class LocalJsonContext : JsonSerializerContext;
