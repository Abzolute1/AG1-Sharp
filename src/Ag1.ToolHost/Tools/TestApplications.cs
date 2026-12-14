using System.Text;
using Ag1.Domain.Tools;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// The .NET test verifier that works in a sandbox (audit 2026-12-02, W): <c>dotnet test</c> talks to each test application over
/// a named pipe, which no container can create (measured: it fails at once, and so does MSBuild's <c>Test</c> target), so the
/// verifier builds in one MSBuild process and then runs each test project that is a Microsoft.Testing.Platform application
/// (or an xUnit v3 project, which hosts itself) with <c>dotnet run --no-build</c>, which starts its executable directly
/// (measured: it runs and prints its totals). A project that only VSTest can run is named, with the reason, and not run, and
/// the check fails rather than pass on tests it did not run. The verifier's test command asks for this with
/// <see cref="Marker"/> among its arguments, which the action digest binds.
/// </summary>
internal static class TestApplications
{
    /// <summary>The argument of the dotnet verifier's test command that asks for this way of running the tests.</summary>
    public const string Marker = "-p:Ag1RunTestApplications=true";

    /// <summary>The most test projects one check runs.</summary>
    public const int MaxProjects = 64;

    private static readonly string[] Skipped = ["bin", "obj", "node_modules", ".git", ".vs"];

    /// <summary>Markers of a project that runs as its own test application.</summary>
    private static readonly string[] SelfHosted = ["xunit.v3", "UseMicrosoftTestingPlatformRunner>true", "EnableMSTestRunner>true", "EnableNUnitRunner>true", "TUnit", "MSTest.Sdk", "Microsoft.Testing.Platform"];

    /// <summary>Markers of a test project of any kind.</summary>
    private static readonly string[] Testing = ["Microsoft.NET.Test.Sdk", "<IsTestProject>true", "xunit", "MSTest", "NUnit", .. SelfHosted];

    /// <summary>Whether <paramref name="invocation"/> is the dotnet verifier's test command asking for its test applications to be run.</summary>
    public static bool Requested(VerifierInvocation invocation) =>
        string.Equals(invocation.Verifier, "dotnet", StringComparison.Ordinal)
        && string.Equals(invocation.Kind, "test", StringComparison.Ordinal)
        && invocation.Arguments.Contains(Marker, StringComparer.Ordinal);

    /// <summary>
    /// The test projects below <paramref name="directory"/>, relative to it and in path order: those that run as their own
    /// application, and those only VSTest runs. A project's own file and the <c>Directory.Build.props</c> and
    /// <c>Directory.Build.targets</c> above it, up to <paramref name="directory"/>, are read; no link is entered.
    /// </summary>
    public static (IReadOnlyList<string> Runnable, IReadOnlyList<string> VSTestOnly) Find(string directory)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        var runnable = new List<string>();
        var vstest = new List<string>();
        var pending = new Stack<string>([directory]);
        while (pending.Count > 0 && runnable.Count + vstest.Count < MaxProjects)
        {
            string current = pending.Pop();
            foreach (string project in Directory.EnumerateFiles(current, "*.csproj", options).Order(StringComparer.Ordinal))
            {
                string text = Read(project) + Imports(Path.GetDirectoryName(project)!, directory);
                bool selfHosted = SelfHosted.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase));
                if (selfHosted || Testing.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase)))
                {
                    (selfHosted ? runnable : vstest).Add(Path.GetRelativePath(directory, project));
                }
            }

            foreach (string child in Directory.EnumerateDirectories(current, "*", options).OrderDescending(StringComparer.Ordinal))
            {
                if (!Skipped.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
                {
                    pending.Push(child);
                }
            }
        }

        return ([.. runnable.Order(StringComparer.Ordinal)], [.. vstest.Order(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// The text after <c>cmd /d /s /c</c>: the build, stopping on failure; each runnable project's tests, every one run whatever
    /// the one before did; a line for each project only VSTest runs; and an exit code that fails when anything failed or was
    /// not run. With no test project at all it says so in the words of the dotnet verifier's "no tests" rule.
    /// </summary>
    public static string Script(string dotnet, IReadOnlyList<string> buildArguments, IReadOnlyList<string> runnable, IReadOnlyList<string> vstestOnly)
    {
        var script = new StringBuilder();
        Quoted(script, dotnet);
        foreach (string argument in buildArguments)
        {
            script.Append(' ');
            Quoted(script, argument);
        }

        script.Append(" || exit /b 1");
        foreach (string project in runnable)
        {
            script.Append(" & (");
            Quoted(script, dotnet);
            script.Append(" run --project ");
            Quoted(script, project);
            script.Append(" --no-build || set AG1S_TESTS_FAILED=1)");
        }

        foreach (string project in vstestOnly)
        {
            script.Append(" & echo ").Append(Plain(project)).Append(" runs only under VSTest, through dotnet test, which needs a named pipe that a sandbox cannot create: it was not run. & set AG1S_TESTS_FAILED=1");
        }

        if (runnable.Count == 0 && vstestOnly.Count == 0)
        {
            script.Append(" & echo No test is available in this workspace.");
        }

        return script.Append(" & if defined AG1S_TESTS_FAILED exit /b 1").ToString();
    }

    private static string Imports(string from, string root)
    {
        var text = new StringBuilder();
        for (string? folder = from; folder is not null && Inside(folder, root); folder = Path.GetDirectoryName(folder))
        {
            text.Append(Read(Path.Combine(folder, "Directory.Build.props"))).Append(Read(Path.Combine(folder, "Directory.Build.targets"))).Append(Read(Path.Combine(folder, "Directory.Packages.props")));
        }

        return text.ToString();
    }

    private static bool Inside(string folder, string root) =>
        string.Equals(Path.TrimEndingDirectorySeparator(folder), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase)
        || folder.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string Read(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllText(file) : string.Empty;
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    /// <summary>A project path where <c>cmd</c> would read none of it as an operator.</summary>
    private static string Plain(string text) => new([.. text.Where(static c => c is not ('&' or '|' or '<' or '>' or '^' or '(' or ')' or '%' or '"'))]);

    private static void Quoted(StringBuilder script, string text) => script.Append('"').Append(text.Replace("\"", string.Empty, StringComparison.Ordinal)).Append('"');
}
