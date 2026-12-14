namespace Ag1.Contracts.Tools;

/// <summary>
/// The file a tool result shows lines of. A stub that stands in for such a result names the file by this, so
/// the reference outlives the result's text (design spec §7.12.4).
/// </summary>
/// <param name="Path">The path relative to the workspace root.</param>
/// <param name="Sha256">The digest of the whole file when it was read, as 64 hex digits.</param>
/// <param name="FirstLine">The first line shown, counted from 1.</param>
/// <param name="LastLine">The last line shown.</param>
public sealed record ResultSource(string Path, string Sha256, int FirstLine, int LastLine);
