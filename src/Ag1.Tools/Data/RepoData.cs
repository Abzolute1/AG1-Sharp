namespace Ag1.Tools.Data;

/// <summary>What <c>repo</c> reports (plan revision 49, E1, E3).</summary>
/// <param name="Action">The action that ran.</param>
/// <param name="ExitCode">git's exit code; null when it was stopped.</param>
/// <param name="Head">The start of git's output, as much as a result shows.</param>
/// <param name="OutputBytes">How long the whole output was.</param>
/// <param name="OutputSha256">The SHA-256 of the whole output.</param>
/// <param name="TimedOut">Whether it ran into its time limit.</param>
/// <param name="OutputLimit">Whether it wrote more than 8 MiB and was stopped.</param>
public sealed record RepoData(string Action, int? ExitCode, string Head, long OutputBytes, string OutputSha256, bool TimedOut, bool OutputLimit);
