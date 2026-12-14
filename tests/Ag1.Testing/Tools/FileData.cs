namespace Ag1.Testing.Tools;

/// <summary>What the scripted tool host's <c>read</c> returns as its result data.</summary>
/// <param name="Path">The file.</param>
/// <param name="Sha256">The digest of its content, as 64 hex digits.</param>
/// <param name="Text">Its content.</param>
public sealed record FileData(string Path, string Sha256, string Text);
