namespace Ag1.Tools.Arguments;

/// <summary>The arguments of <c>repo</c> (plan revision 49, E1).</summary>
/// <param name="Action"><c>status</c>, <c>diff</c>, <c>log</c>, <c>show</c> or <c>blame</c>.</param>
/// <param name="Path">The file or directory, for <c>diff</c>, <c>log</c> and <c>blame</c>.</param>
/// <param name="Staged">For <c>diff</c>: the staged changes rather than the working tree's.</param>
/// <param name="Max">For <c>log</c>: how many commits, at most 200.</param>
/// <param name="Rev">For <c>show</c>: the commit.</param>
public sealed record RepoArguments(string Action, string? Path = null, bool? Staged = null, int? Max = null, string? Rev = null);
