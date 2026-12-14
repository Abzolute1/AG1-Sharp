using System.Text.Json.Serialization;

namespace Ag1.Tools.Arguments;

/// <summary>The arguments of <c>web_download</c>.</summary>
/// <param name="Address">The public HTTPS URL of the raster image.</param>
/// <param name="Path">The new or known workspace path that receives the bytes.</param>
/// <param name="ExpectedSha256">The expected current digest, or <c>absent</c> for a new file.</param>
public sealed record WebDownloadArguments([property: JsonPropertyName("url")] string Address, string Path, string ExpectedSha256);
