namespace Ag1.Tools.Data;

/// <summary>
/// <c>.ag1s/verify.json</c> as the tool host's internal <c>detect</c> read it (plan revision 42, R9): its size, and,
/// when it is at most 64 KiB of UTF-8 text, its SHA-256 and its text; otherwise what kept it from being read.
/// </summary>
/// <param name="Bytes">The file's size in bytes; 0 when it could not be opened.</param>
/// <param name="Sha256">The SHA-256 of its bytes in lower-case hex; null when they were not read.</param>
/// <param name="Text">Its text; null when it was not read or is not UTF-8.</param>
/// <param name="Problem">Why it was not read, or is not text; null when it was.</param>
public sealed record VerifyFileData(long Bytes, string? Sha256, string? Text, string? Problem);
