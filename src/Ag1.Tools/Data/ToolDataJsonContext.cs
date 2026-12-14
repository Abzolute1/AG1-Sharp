using System.Text.Json.Serialization;
using Ag1.Tools.Arguments;

namespace Ag1.Tools.Data;

/// <summary>
/// Source-generated JSON for the typed arguments and results of the tools. Arguments have already passed the
/// tool's schema when they are read here; unknown members are refused all the same.
/// </summary>
[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    AllowDuplicateProperties = false,
    MaxDepth = 64)]
[JsonSerializable(typeof(ReadArguments))]
[JsonSerializable(typeof(LsArguments))]
[JsonSerializable(typeof(GrepArguments))]
[JsonSerializable(typeof(FindArguments))]
[JsonSerializable(typeof(WriteArguments))]
[JsonSerializable(typeof(EditArguments))]
[JsonSerializable(typeof(ShellArguments))]
[JsonSerializable(typeof(DigestArguments))]
[JsonSerializable(typeof(IdentityArguments))]
[JsonSerializable(typeof(RepoArguments))]
[JsonSerializable(typeof(RestoreArguments))]
[JsonSerializable(typeof(RestoreData))]
[JsonSerializable(typeof(JobArguments))]
[JsonSerializable(typeof(JobData))]
[JsonSerializable(typeof(SourceContextArguments))]
[JsonSerializable(typeof(CheckInvocationArguments))]
[JsonSerializable(typeof(ReadData))]
[JsonSerializable(typeof(LsData))]
[JsonSerializable(typeof(GrepData))]
[JsonSerializable(typeof(FindData))]
[JsonSerializable(typeof(WriteData))]
[JsonSerializable(typeof(EditData))]
[JsonSerializable(typeof(ShellData))]
[JsonSerializable(typeof(StrengthData))]
[JsonSerializable(typeof(DigestData))]
[JsonSerializable(typeof(IdentityData))]
[JsonSerializable(typeof(RepoData))]
[JsonSerializable(typeof(SourceContextData))]
[JsonSerializable(typeof(DetectData))]
[JsonSerializable(typeof(WebSearchArguments))]
[JsonSerializable(typeof(WebFetchArguments))]
[JsonSerializable(typeof(WebDownloadArguments))]
[JsonSerializable(typeof(WebSearchData))]
[JsonSerializable(typeof(WebFetchData))]
[JsonSerializable(typeof(WebDownloadData))]
internal sealed partial class ToolDataJsonContext : JsonSerializerContext;
