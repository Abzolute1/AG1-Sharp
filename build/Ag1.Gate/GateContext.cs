using System.Globalization;
using Ag1.Domain.Ports;

namespace Ag1.Gate;

/// <summary>What a step can see and do: where things are, how to run a command, and what earlier steps measured.</summary>
internal sealed class GateContext
{
    private readonly ChildProcess _process;
    private readonly List<CommandResult> _commands = [];
    private int _commandNumber;

    public GateContext(string repositoryRoot, string phase, bool release, ChildProcess process, IIdSource? ids = null)
    {
        RepositoryRoot = repositoryRoot;
        Phase = phase;
        Release = release;
        _process = process;
        Ids = ids ?? new UuidV7IdSource(TimeProvider.System);
        GateDirectory = Path.Combine(repositoryRoot, "artifacts", "gates", phase);
        PublishDirectory = Path.Combine(repositoryRoot, "artifacts", "publish", phase);
        PerfDirectory = Path.Combine(repositoryRoot, "artifacts", "perf");
        HttpCacheDirectory = Path.GetFullPath(Path.Combine(repositoryRoot, ChildEnvironment.HttpCache));
    }

    /// <summary>The repository root; every command runs from here.</summary>
    public string RepositoryRoot { get; }

    /// <summary>The phase being gated, for example <c>P1</c>.</summary>
    public string Phase { get; }

    /// <summary>Whether release-only steps run.</summary>
    public bool Release { get; }

    /// <summary>The source of unique path suffixes used by the gate's transient artifacts.</summary>
    public IIdSource Ids { get; }

    /// <summary><c>artifacts/gates/P&lt;n&gt;</c>.</summary>
    public string GateDirectory { get; }

    /// <summary><c>artifacts/publish/P&lt;n&gt;</c>.</summary>
    public string PublishDirectory { get; }

    /// <summary><c>artifacts/perf</c>: where performance tests write <c>name=value</c> lines.</summary>
    public string PerfDirectory { get; }

    /// <summary>NuGet's HTTP cache for the steps of this run. It is emptied at the start and must still be empty at the end.</summary>
    public string HttpCacheDirectory { get; }

    /// <summary>Test results by project, filled by the test steps for the report.</summary>
    public List<TestRunSummary> TestRuns { get; } = [];

    /// <summary>The two x64-only checks from this same hosted P8 workflow, when running on Windows 11 ARM64.</summary>
    public Steps.NativeDesktop? Desktop { get; init; }

    /// <summary>Line coverage by assembly, filled by the coverage step for the report.</summary>
    public SortedDictionary<string, double> Coverage { get; } = new(StringComparer.Ordinal);

    /// <summary>Named measurements (timings, sizes, counts), filled by steps for the report.</summary>
    public SortedDictionary<string, string> Measurements { get; } = new(StringComparer.Ordinal);

    /// <summary>The step outcomes so far, for the report step.</summary>
    public List<StepOutcome> Outcomes { get; } = [];

    /// <summary>Runs a command and records it against the current step.</summary>
    public async Task<CommandResult> RunAsync(CommandSpec command, CancellationToken cancellationToken)
    {
        _commandNumber++;
        string file = Path.Combine(
            GateDirectory,
            "logs",
            string.Create(CultureInfo.InvariantCulture, $"{_commandNumber:D2}-{command.OutputName}.log"));
        CommandResult result = await _process.RunAsync(command, file, cancellationToken).ConfigureAwait(false);
        _commands.Add(command.OmitOutputFromLog ? result with { Output = string.Empty } : result);
        return result;
    }

    /// <summary>Copies the <c>name=value</c> lines the performance tests wrote into the measurements of the report.</summary>
    public void LoadPerfMeasurements()
    {
        if (!Directory.Exists(PerfDirectory))
        {
            return;
        }

        foreach (string line in Directory.EnumerateFiles(PerfDirectory, "*.txt").Order(StringComparer.Ordinal).SelectMany(File.ReadLines))
        {
            int separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator > 0)
            {
                Measurements[line[..separator]] = line[(separator + 1)..];
            }
        }
    }

    /// <summary>Hands over the commands recorded since the last call.</summary>
    public IReadOnlyList<CommandResult> TakeCommands()
    {
        CommandResult[] taken = [.. _commands];
        _commands.Clear();
        return taken;
    }

    /// <summary>A path relative to the repository root, with forward slashes, for reports.</summary>
    public string Relative(string path) => Path.GetRelativePath(RepositoryRoot, path).Replace('\\', '/');
}
