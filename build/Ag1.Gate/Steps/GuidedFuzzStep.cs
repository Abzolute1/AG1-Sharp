using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Ag1.Gate.Steps;

/// <summary>
/// G5 <c>guided fuzzing</c>, release-only (design spec P5.4 contract 12 and P5.7; plan revision 69,
/// design notes C5): each of the seven targets runs 300 s under the libFuzzer driver, from a copy
/// of its committed seeds, in an instrumented copy of <c>ag1s-fuzz</c>. The driver is the release asset the owner allowed,
/// refused unless its SHA-256 is the pinned one. Any input the driver keeps as a finding fails the step.
/// </summary>
internal sealed partial class GuidedFuzzStep : GateStep
{
    /// <summary>The variable that names another place for the driver.</summary>
    public const string DriverVariable = "AG1S_LIBFUZZER";

    /// <summary>The SHA-256 of <c>libfuzzer-dotnet-windows.exe</c> of release v2025.05.02.0904 (row A-P5-02).</summary>
    public const string DriverSha256 = "17af5b3f6ff4d2c57b44b9a35c13051b570eb66f0557d00015df3832709050bf";

    /// <summary>The variable the runner reads its target's name from.</summary>
    public const string TargetVariable = "AG1S_FUZZ_TARGET";

    /// <summary>The seconds each target runs, as contract 12 says.</summary>
    public const int SecondsPerTarget = 300;

    /// <summary>The seconds after which a target's run is ended and counted as failed.</summary>
    public const int BoundSeconds = 420;

    /// <summary>The seven targets of <c>Ag1.Fuzz</c> (P5's five and P8.4 contract 3's two), in the order they run; each has a corpus folder of that name.</summary>
    public static readonly IReadOnlyList<string> Targets = ["sse", "anthropic", "openai", "frames", "canonical-json", "mcp-wire", "paths"];

    public override string Id => "G5";

    public override string Title => "guided fuzzing";

    public override bool ReleaseOnly => true;

    /// <summary>Where the driver is looked for: <see cref="DriverVariable"/>, or its folder under <c>artifacts/tools</c>.</summary>
    public static string DriverPath(string repositoryRoot, string? named) =>
        string.IsNullOrWhiteSpace(named)
            ? Path.Combine(repositoryRoot, "artifacts", "tools", "libfuzzer-dotnet", "v2025.05.02.0904", "libfuzzer-dotnet-windows.exe")
            : Path.GetFullPath(named);

    /// <summary>Why the file at <paramref name="path"/> may not be run as the driver, or null when it may.</summary>
    public static string? DriverProblem(string path)
    {
        if (!File.Exists(path))
        {
            return $"the libFuzzer driver is not at {path}; it is libfuzzer-dotnet-windows.exe of release v2025.05.02.0904";
        }

        using FileStream file = File.OpenRead(path);
        string actual = Convert.ToHexStringLower(SHA256.HashData(file));
        return string.Equals(actual, DriverSha256, StringComparison.Ordinal)
            ? null
            : $"the libFuzzer driver at {path} has SHA-256 {actual}, not the pinned {DriverSha256}; it is not run";
    }

    /// <summary>Writes each committed seed of <paramref name="committed"/> as its bytes into <paramref name="corpus"/>; returns how many.</summary>
    public static int WriteSeedCorpus(string committed, string corpus)
    {
        Directory.CreateDirectory(corpus);
        string[] seeds = [.. Directory.GetFiles(committed, "*.hex").Order(StringComparer.Ordinal)];
        foreach (string seed in seeds)
        {
            string text = File.ReadAllText(seed).Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal);
            File.WriteAllBytes(Path.Combine(corpus, Path.GetFileNameWithoutExtension(seed)), Convert.FromHexString(text));
        }

        return seeds.Length;
    }

    /// <summary>The driver's arguments for one target.</summary>
    public static IReadOnlyList<string> DriverArguments(string runner, string corpus, string findingsPrefix) =>
    [
        "-timeout=10",
        string.Create(CultureInfo.InvariantCulture, $"-max_total_time={SecondsPerTarget}"),
        "-artifact_prefix=" + findingsPrefix,
        "--target_path=dotnet",
        "--target_arg=" + runner,
        corpus,
    ];

    /// <summary>The inputs the driver kept as findings: crashes, timeouts and out-of-memory inputs.</summary>
    public static IReadOnlyList<string> Findings(string findings) =>
        Directory.Exists(findings) ? [.. Directory.GetFiles(findings).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)] : [];

    /// <summary>The number of runs the driver reports at its end, or null when it reports none.</summary>
    public static long? Runs(string output) =>
        DoneLine().Match(output) is { Success: true } done ? long.Parse(done.Groups["runs"].Value, CultureInfo.InvariantCulture) : null;

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        string driver = DriverPath(context.RepositoryRoot, Environment.GetEnvironmentVariable(DriverVariable));
        if (DriverProblem(driver) is { } refused)
        {
            return StepVerdict.Fail(refused);
        }

        string root = Path.Combine(context.GateDirectory, "fuzz");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        string runnerDirectory = Path.Combine(root, "runner");
        string runner = Path.Combine(runnerDirectory, "ag1s-fuzz.dll");
        string findings = Path.Combine(root, "findings");
        Directory.CreateDirectory(findings);
        if (await PrepareAsync(context, runnerDirectory, runner, cancellationToken).ConfigureAwait(false) is { } failed)
        {
            return StepVerdict.Fail(failed);
        }

        var problems = new List<string>();
        var ran = new List<string>();
        foreach (string target in Targets)
        {
            (string? problem, string? summary) = await FuzzAsync(context, driver, runner, root, findings, target, cancellationToken).ConfigureAwait(false);
            if (problem is not null)
            {
                problems.Add(problem);
            }

            if (summary is not null)
            {
                ran.Add(summary);
            }
        }

        return Judge(problems, Findings(findings), ran);
    }

    /// <summary>The step's verdict: it passes only with no problem and no finding.</summary>
    public static StepVerdict Judge(IReadOnlyList<string> problems, IReadOnlyList<string> findings, IReadOnlyList<string> ran)
    {
        string[] all = [.. problems, .. findings.Select(static finding => "finding " + finding)];
        return all.Length == 0
            ? StepVerdict.Pass(string.Create(CultureInfo.InvariantCulture, $"{Targets.Count} targets, {SecondsPerTarget} s each, no finding: {string.Join("; ", ran)}"))
            : StepVerdict.Fail(string.Create(CultureInfo.InvariantCulture, $"{all.Length} problems: {string.Join("; ", all)}"));
    }

    /// <summary>Why one target's run failed, or null when it ran its time: the driver exits 0 and prints its Done line.</summary>
    public static string? RunProblem(string target, int exitCode, long? runs) =>
        exitCode == 0 && runs is not null
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"{target}: the driver exited {exitCode}{(runs is null ? " without its Done line" : string.Empty)}");

    /// <summary>Publishes the runner and instruments its copy of the code under fuzz; returns why that failed, or null.</summary>
    private static async Task<string?> PrepareAsync(GateContext context, string runnerDirectory, string runner, CancellationToken cancellationToken)
    {
        CommandResult published = await context.RunAsync(
            CommandSpec.Dotnet("publish-fuzz-runner", "publish", "tests/Ag1.Fuzz.Runner/Ag1.Fuzz.Runner.csproj", "-c", "Release", "-o", context.Relative(runnerDirectory)),
            cancellationToken).ConfigureAwait(false);
        if (published.ExitCode != 0 || !File.Exists(runner))
        {
            return $"publishing ag1s-fuzz exited {published.ExitCode}";
        }

        CommandResult instrumented = await context.RunAsync(CommandSpec.Dotnet("instrument-fuzz-runner", runner, "instrument", runnerDirectory), cancellationToken).ConfigureAwait(false);
        return instrumented.ExitCode == 0 ? null : $"instrumenting ag1s-fuzz exited {instrumented.ExitCode}";
    }

    /// <summary>Runs one target under the driver; returns its problem, if any, and the line the report keeps.</summary>
    private static async Task<(string? Problem, string? Summary)> FuzzAsync(GateContext context, string driver, string runner, string root, string findings, string target, CancellationToken cancellationToken)
    {
        string corpus = Path.Combine(root, "corpus", target);
        int seeds = WriteSeedCorpus(Path.Combine(context.RepositoryRoot, "fixtures", "fuzz", target), corpus);
        if (seeds == 0)
        {
            return ($"{target}: no committed seeds", null);
        }

        using var bound = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bound.CancelAfter(TimeSpan.FromSeconds(BoundSeconds));
        CommandResult result;
        try
        {
            var environment = new Dictionary<string, string>(StringComparer.Ordinal) { [TargetVariable] = target };
            result = await context.RunAsync(new CommandSpec(driver, DriverArguments(runner, corpus, Path.Combine(findings, target + "-")), "fuzz-" + target, environment), bound.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (string.Create(CultureInfo.InvariantCulture, $"{target}: still running after {BoundSeconds} s, ended"), null);
        }

        long? runs = Runs(result.Output);
        int files = Directory.GetFiles(corpus).Length;
        context.Measurements["fuzz_" + target + "_runs"] = runs?.ToString(CultureInfo.InvariantCulture) ?? "none";
        context.Measurements["fuzz_" + target + "_corpus_files"] = files.ToString(CultureInfo.InvariantCulture);
        string summary = string.Create(CultureInfo.InvariantCulture, $"{target} {runs?.ToString(CultureInfo.InvariantCulture) ?? "?"} runs, corpus {seeds} to {files}");
        return (RunProblem(target, result.ExitCode, runs), summary);
    }

    [GeneratedRegex(@"^Done (?<runs>\d+) runs in \d+ second", RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, MatchTimeoutMilliseconds)]
    private static partial Regex DoneLine();

    private const int MatchTimeoutMilliseconds = 1000;
}
