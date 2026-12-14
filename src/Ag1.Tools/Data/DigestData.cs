namespace Ag1.Tools.Data;

/// <summary>What <c>digest</c> found: each named file with its SHA-256, in the order asked.</summary>
/// <param name="Files">The files.</param>
public sealed record DigestData(IReadOnlyList<DigestedFile> Files);
