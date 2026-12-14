namespace Ag1.Tools.Arguments;

/// <summary>The arguments of <c>shell</c>.</summary>
/// <param name="Command">The command line.</param>
/// <param name="Shell">The shell.</param>
/// <param name="TimeoutMs">The time limit.</param>
/// <param name="Cwd">The working folder.</param>
/// <param name="Description">What the command is for, in the model's words (2026-12-03): shown to the owner, never run.</param>
public sealed record ShellArguments(string Command, string? Shell = null, int? TimeoutMs = null, string? Cwd = null, string? Description = null);
