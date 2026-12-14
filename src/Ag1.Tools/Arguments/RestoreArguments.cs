namespace Ag1.Tools.Arguments;

/// <summary>The arguments of the internal <c>restore</c> (plan revision 50, U3): without content, the file is removed.</summary>
public sealed record RestoreArguments(string Path, string ExpectedSha256, string? ContentBase64 = null);
