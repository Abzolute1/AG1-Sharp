namespace Ag1.Testing.Tools;

/// <summary><c>.ag1s/verify.json</c> as <c>detect</c> reports it: its size, digest and text, or why it was not read.</summary>
/// <param name="Bytes">Its size.</param>
/// <param name="Sha256">The SHA-256 of its bytes in hex; null when they were not read.</param>
/// <param name="Text">Its text; null when it was not read.</param>
/// <param name="Problem">Why it was not read; null when it was.</param>
public sealed record VerifyFileData(long Bytes, string? Sha256, string? Text, string? Problem);
