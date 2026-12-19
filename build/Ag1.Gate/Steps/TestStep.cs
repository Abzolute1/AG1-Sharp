using System.Globalization;
using System.Xml.Linq;

namespace Ag1.Gate.Steps;

/// <summary>
/// G5 and G6: one test project, run once. It passes only with exit code 0, at least one test, none failed and
/// none skipped - the gate never retries (design spec §10.4).
/// </summary>
internal sealed class TestStep : GateStep
{
    private readonly string _project;
    private readonly string _resultsName;
    private readonly bool _coverage;
    private readonly string[] _filter;

    /// <summary>Creates the step for one test project.</summary>
    /// <param name="id">G5 for unit suites, G6 for the crash suite.</param>
    /// <param name="project">The test project name, for example <c>Ag1.Domain.Tests</c>.</param>
    /// <param name="resultsName">The results folder under <c>tests/</c>.</param>
    /// <param name="coverage">Whether to collect cobertura coverage.</param>
    /// <param name="filter">
    /// Test-runner arguments that choose a part of the project, for example <c>--filter-namespace X</c>. A filter
    /// only divides a project between two steps; between them the steps still run every test.
    /// </param>
    public TestStep(string id, string project, string resultsName, bool coverage, params string[] filter)
    {
        Id = id;
        _project = project;
        _resultsName = resultsName;
        _coverage = coverage;
        _filter = filter;
    }

    public override string Id { get; }

    public override string Title => Name ?? "tests " + _project;

    /// <summary>The step's title when it is not <c>tests</c> and the project's name; null for that one.</summary>
    public string? Name { get; init; }

    /// <summary>Variables the test run is given on top of the gate's environment, made from the gate's context; null for none.</summary>
    public Func<GateContext, IReadOnlyDictionary<string, string>>? Environment { get; init; }

    internal CommandSpec BuildCommand(GateContext context, string? temp = null)
    {
        string results = context.Relative(Path.Combine(context.GateDirectory, "tests", _resultsName));
        string[] arguments = _coverage
            ? ["test", "--project", $"tests/{_project}/{_project}.csproj", "-c", "Release", "--coverage", "--coverage-output-format", "cobertura", "--report-trx", "--results-directory", results, .. _filter]
            : ["test", "--project", $"tests/{_project}/{_project}.csproj", "-c", "Release", "--report-trx", "--results-directory", results, .. _filter];
        // Keep a stuck suite from consuming the entire hosted job and losing every other test result.
        // The test platform gets time to report the long-running cases before the outer process limit.
        int minutes = _project switch
        {
            "Ag1.Kernel.Tests" => 60,
            "Ag1.Cli.Tests" => 15,
            "Ag1.Desktop.UiTests" => 110,
            "Ag1.Setup.UiTests" => 35,
            _ => 40,
        };
        arguments = [.. arguments, "--timeout", minutes.ToString(CultureInfo.InvariantCulture) + "m", "--long-running", "120", "--no-ansi"];

        IReadOnlyDictionary<string, string>? variables = Environment?.Invoke(context);
        if (string.Equals(_project, "Ag1.Desktop.UiTests", StringComparison.Ordinal) && !string.Equals(
            Path.GetPathRoot(temp ?? Path.GetTempPath()), Path.GetPathRoot(context.RepositoryRoot), StringComparison.OrdinalIgnoreCase))
        {
            // The test host must share a file identity with the linked install. NTFS hard links
            // cannot cross from the checkout volume to a profile on another drive.
            string path = Directory.CreateDirectory(Path.Combine(context.GateDirectory, "desktop-temp")).FullName;
            Dictionary<string, string> desktop = variables is null ? new(StringComparer.OrdinalIgnoreCase) : new(variables, StringComparer.OrdinalIgnoreCase);
            desktop["TEMP"] = path;
            desktop["TMP"] = path;
            variables = desktop;
        }

        return CommandSpec.Dotnet("test-" + _resultsName, arguments) with
        {
            Environment = variables,
            Timeout = TimeSpan.FromMinutes(minutes + 5),
        };
    }

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        CommandResult run = await context.RunAsync(BuildCommand(context), cancellationToken).ConfigureAwait(false);

        if (run.ExitCode == 124)
        {
            return StepVerdict.Fail("The test process exceeded its wall-clock limit. See the test log for the last completed cases.");
        }

        string directory = Path.Combine(context.GateDirectory, "tests", _resultsName);
        string? report = Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "*.trx").FirstOrDefault() : null;
        if (report is null)
        {
            return StepVerdict.Fail($"no TRX report was written (exit {run.ExitCode})");
        }

        TestRunSummary summary = ReadCounters(_project, report);
        context.TestRuns.Add(summary);
        string detail = string.Create(CultureInfo.InvariantCulture, $"{summary.Passed}/{summary.Total} passed, {summary.Failed} failed, {summary.Skipped} skipped");
        bool passed = run.ExitCode == 0 && summary.Total > 0 && summary.Failed == 0 && summary.Skipped == 0 && summary.Passed == summary.Total;
        return passed ? StepVerdict.Pass(detail) : StepVerdict.Fail($"{detail} (exit {run.ExitCode})" + FailedCases(report));
    }

    // Emit case names as each suite finishes. The final report may not be available if the whole job is interrupted.
    // Exclude theory arguments, captured output and machine-specific paths from the hosted progress log.
    private static string FailedCases(string report)
    {
        string[] names = [.. XDocument.Load(report).Descendants()
            .Where(static element => element.Name.LocalName is "UnitTestResult" && element.Attribute("outcome")?.Value is "Failed" or "Timeout" or "Aborted")
            .Select(static element => element.Attribute("testName")?.Value ?? string.Empty)
            .Where(static name => name.StartsWith("Ag1.", StringComparison.Ordinal))
            .Select(static name => new string([.. name.TakeWhile(static c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_')]))
            .Distinct(StringComparer.Ordinal).Take(25)];
        return names.Length == 0 ? string.Empty : " Cases: " + string.Join(", ", names);
    }

    /// <summary>Reads the <c>Counters</c> element of a TRX report.</summary>
    public static TestRunSummary ReadCounters(string project, string trxFile)
    {
        XElement counters = XDocument.Load(trxFile).Descendants().First(static element => string.Equals(element.Name.LocalName, "Counters", StringComparison.Ordinal));
        int Read(string name) => int.Parse(counters.Attribute(name)?.Value ?? "0", CultureInfo.InvariantCulture);
        int total = Read("total");
        int passed = Read("passed");
        int failed = Read("failed") + Read("error") + Read("timeout") + Read("aborted");
        return new TestRunSummary(project, total, passed, failed, total - passed - failed);
    }
}
