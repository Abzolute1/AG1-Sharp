namespace Ag1.Domain.Tools;

/// <summary>One file of a manifest.</summary>
/// <param name="Path">Its path relative to the workspace root, with <c>/</c> between its components.</param>
/// <param name="Sha256">The SHA-256 of its bytes, 64 lower-case hex digits.</param>
public sealed record ManifestEntry(string Path, string Sha256);
