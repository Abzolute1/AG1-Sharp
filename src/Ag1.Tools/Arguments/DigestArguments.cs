namespace Ag1.Tools.Arguments;

/// <summary>
/// The arguments of the tool host's internal <c>digest</c> (plan revision 36): the workspace files whose current
/// SHA-256 a task state's <c>file:</c> references name, at most ten.
/// </summary>
/// <param name="Paths">The files, relative to the workspace root.</param>
public sealed record DigestArguments(IReadOnlyList<string> Paths);
