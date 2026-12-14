namespace Ag1.Tools.Arguments;

/// <summary>The arguments of <c>write</c>. <c>Preview</c> is set by the Host alone, to compute the change without making it.</summary>
public sealed record WriteArguments(string Path, string Content, string ExpectedSha256, bool? Preview = null);
