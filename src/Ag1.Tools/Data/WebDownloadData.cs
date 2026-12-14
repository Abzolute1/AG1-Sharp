using System.Text.Json.Serialization;

namespace Ag1.Tools.Data;

/// <summary>What <c>web_download</c> fetched and placed in the workspace.</summary>
public sealed record WebDownloadData(
    [property: JsonPropertyName("url")] string Address,
    [property: JsonPropertyName("finalUrl")] string FinalAddress,
    string Path,
    int Bytes,
    string MediaType,
    IReadOnlyList<WebSource> Sources);
