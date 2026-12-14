using System.Globalization;

namespace Ag1.Testing;

/// <summary>
/// A §10.6 measurement written beside the earlier phases' (<c>artifacts/perf/</c>, git-ignored) for the exit report
/// (plan revision 122, design notes H1).
/// </summary>
public static class PerfRecord
{
    /// <summary>The file P8's budgets are written to.</summary>
    public const string P8File = "P8-budgets.txt";

    /// <summary>Appends <c>name=value</c> to <paramref name="file"/> under <c>artifacts/perf</c>.</summary>
    public static void Write(string file, string name, double value)
    {
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "perf");
        Directory.CreateDirectory(directory);
        string line = string.Create(CultureInfo.InvariantCulture, $"{name}={value:F3}");
        File.AppendAllText(Path.Combine(directory, file), line + "\n");
    }
}
