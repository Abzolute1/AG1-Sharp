namespace Ag1.Testing.Tools;

/// <summary>A command's run as the real <c>shell</c> and <c>check</c> report it (the tool host's <c>ShellData</c>).</summary>
/// <param name="Shell">The shell or verifier.</param>
/// <param name="ExitCode">The exit code; null when the run was stopped.</param>
/// <param name="TimedOut">Whether its time limit stopped it.</param>
/// <param name="OutputLimit">Whether its output limit stopped it.</param>
/// <param name="OutputBytes">How much it wrote.</param>
/// <param name="OutputSha256">The digest of everything it wrote, in hex.</param>
/// <param name="Tail">The end of what it wrote.</param>
public sealed record RunData(string Shell, int? ExitCode, bool TimedOut, bool OutputLimit, long OutputBytes, string OutputSha256, string Tail);
