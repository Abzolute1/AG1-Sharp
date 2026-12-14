namespace Ag1.Tools.Data;

/// <summary>One file <c>digest</c> was asked about.</summary>
/// <param name="Path">The path as asked.</param>
/// <param name="Sha256">Its SHA-256 as 64 lower-case hex digits, or null when no file has that path.</param>
public sealed record DigestedFile(string Path, string? Sha256);
