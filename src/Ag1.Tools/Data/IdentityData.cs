namespace Ag1.Tools.Data;

/// <summary>What <c>identity</c> found (plan revision 47, R10).</summary>
/// <param name="Path">The path as asked.</param>
/// <param name="Identity">
/// <c>volume serial:file id:size:last write:change time</c>, or null when the path names no file.
/// </param>
public sealed record IdentityData(string Path, string? Identity);
