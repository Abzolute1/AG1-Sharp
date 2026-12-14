namespace Ag1.Gate;

/// <summary>What happened when a step's command ran (design spec §9.0 rule 2).</summary>
/// <param name="CommandLine">The recorded command line.</param>
/// <param name="ExitCode">The process exit code.</param>
/// <param name="Duration">How long it ran.</param>
/// <param name="OutputFile">The file holding its combined standard output and error.</param>
/// <param name="Output">The same output, in memory, for the step's pass condition.</param>
internal sealed record CommandResult(string CommandLine, int ExitCode, TimeSpan Duration, string OutputFile, string Output)
{
    /// <summary>Whether any output line reports a compiler or MSBuild warning.</summary>
    public bool HasWarningLine => Output.Contains("warning ", StringComparison.Ordinal);
}
