namespace Ag1.Tools.Arguments;

/// <summary>
/// The arguments of <c>edit</c>. <c>Preview</c> is set by the Host alone, to compute the change without making it.
/// <c>PreviewedSha256</c> is set by the Kernel alone, after a dry run that found the file in another state than the call expects:
/// the state that dry run found and showed, the only one in which such an edit is made (2026-12-11).
/// </summary>
public sealed record EditArguments(string Path, string ExpectedSha256, IReadOnlyList<EditStep> Edits, bool? Preview = null, string? PreviewedSha256 = null);
