namespace Ag1.Tools.Arguments;

/// <summary>The arguments of the tool host's internal <c>identity</c> (plan revision 47, R10): one workspace path.</summary>
/// <param name="Path">The path, relative to the workspace root.</param>
public sealed record IdentityArguments(string Path);
