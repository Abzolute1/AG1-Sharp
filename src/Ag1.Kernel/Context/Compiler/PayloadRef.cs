namespace Ag1.Kernel.Context.Compiler;

/// <summary>Where the content of a completed <c>write</c> or <c>edit</c> call is kept once the call's arguments leave the projection.</summary>
/// <param name="Path">The file the call changed, relative to the workspace root.</param>
/// <param name="ArtifactId">The artifact that holds the call's arguments.</param>
/// <param name="Bytes">The size of the arguments in bytes.</param>
/// <param name="Sha256">The SHA-256 of the arguments, 64 hex digits.</param>
internal sealed record PayloadRef(string Path, string ArtifactId, long Bytes, string Sha256);
