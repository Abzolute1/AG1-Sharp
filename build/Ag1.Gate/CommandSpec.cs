namespace Ag1.Gate;

/// <summary>A child process a step wants to run.</summary>
/// <param name="FileName">The executable.</param>
/// <param name="Arguments">Its arguments, one element each (no shell quoting involved).</param>
/// <param name="OutputName">The base name of the file that receives its combined output.</param>
/// <param name="Environment">Variables set for this command on top of the gate environment; null for none.</param>
internal sealed record CommandSpec(string FileName, IReadOnlyList<string> Arguments, string OutputName, IReadOnlyDictionary<string, string>? Environment = null)
{
    /// <summary>Inspect the output in memory without recording machine inventories in the log or report.</summary>
    public bool OmitOutputFromLog { get; init; }

    /// <summary>Optional wall-clock limit including startup and shutdown of an external test runner.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>The command line as recorded in the gate report.</summary>
    public string Display => FileName + " " + string.Join(' ', Arguments.Select(static a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a));

    /// <summary>A <c>dotnet</c> command.</summary>
    public static CommandSpec Dotnet(string outputName, params string[] arguments) => new("dotnet", arguments, outputName);
}
