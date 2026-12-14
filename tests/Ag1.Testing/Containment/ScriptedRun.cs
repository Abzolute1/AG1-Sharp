namespace Ag1.Testing.Containment;

/// <summary>What a <see cref="RecordingLauncher"/> makes the next launched process do.</summary>
/// <param name="ExitCode">The exit code of the process.</param>
/// <param name="Output">What it writes to standard output.</param>
/// <param name="Error">What it writes to standard error.</param>
/// <param name="TimedOut">Whether it ran into its wall-clock limit.</param>
public sealed record ScriptedRun(int ExitCode = 0, string Output = "", string Error = "", bool TimedOut = false);
