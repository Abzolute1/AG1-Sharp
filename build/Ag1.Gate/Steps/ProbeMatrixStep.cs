using System.Globalization;
using System.Security.Cryptography;

namespace Ag1.Gate.Steps;

/// <summary>
/// G6 for phase 2, the containment probes (design spec P2.7): the probe harness creates a temporary workspace
/// and canaries, grants the workspace, runs <c>ag1s-probe run</c> inside T1, T2 and T3, compares every result
/// with the matrix, revokes, and looks at what is left. The step passes when every asserted expectation is met
/// (30 in each tier since plan revision 7) and the machine is clean afterwards; a probe that was allowed where it must be blocked fails
/// the gate, and its id is printed.
/// </summary>
internal sealed class ProbeMatrixStep : GateStep
{
    /// <summary>The namespace of the harness's matrix tests.</summary>
    public const string MatrixNamespace = "Ag1.Probe.Tests.Probe";

    /// <summary>The file the harness writes the measured matrix to, under <c>artifacts/perf</c>.</summary>
    public const string ReportName = "P2-probe-matrix.txt";

    /// <summary>The variable through which the harness is told which probe file to run (plan revision 13, row S-P2-12).</summary>
    public const string PublishedProbeVariable = "AG1S_PROBE_PATH";

    private static readonly (string Tier, int Asserted)[] Expected = [("T1", 30), ("T2", 30), ("T3", 30)];

    /// <summary>The digests the harness records of the probe file it ran, each of which must be G7's file's.</summary>
    private static readonly string[] RanProbe = ["probe_sha256", "probe_hook_sha256", "probe_T1_executable_sha256", "probe_T2_executable_sha256", "probe_T3_executable_sha256"];

    // The harness runs the file G7 published, whose digest the gate report records, not a copy the build made.
    private readonly TestStep _harness = new("G6", "Ag1.Probe.Tests", "probe-matrix", coverage: true, "--filter-namespace", MatrixNamespace)
    {
        Environment = static context => new Dictionary<string, string>(StringComparer.Ordinal) { [PublishedProbeVariable] = ProbePublishStep.ProbePath(context) },
    };

    public override string Id => "G6";

    public override string Title => "containment probes";

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        CommandResult before = await InventoryAsync(context, "before-probes", cancellationToken).ConfigureAwait(false);
        StepVerdict harness = await _harness.RunAsync(context, cancellationToken).ConfigureAwait(false);
        CommandResult after = await InventoryAsync(context, "after-probes", cancellationToken).ConfigureAwait(false);
        string report = Path.Combine(context.PerfDirectory, ReportName);
        string published = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(ProbePublishStep.ProbePath(context), cancellationToken).ConfigureAwait(false)));
        List<string> problems = File.Exists(report)
            ? [.. Judge(await File.ReadAllLinesAsync(report, cancellationToken).ConfigureAwait(false)), .. RanOtherProbe(await File.ReadAllLinesAsync(report, cancellationToken).ConfigureAwait(false), published)]
            : ["the harness wrote no probe matrix"];
        if (InventoryProblem(before, after) is { } inventory)
        {
            problems.Add(inventory);
        }

        if (!harness.Passed)
        {
            return StepVerdict.Fail(string.Join("; ", [harness.Detail, .. problems]));
        }

        if (problems.Count > 0)
        {
            return StepVerdict.Fail(string.Join("; ", problems));
        }

        return StepVerdict.Pass($"{Network(await File.ReadAllLinesAsync(report, cancellationToken).ConfigureAwait(false))}; T1 30/30, T2 30/30, T3 30/30 expectations met; no ag1s profiles, canaries or ended test manifests before or after");
    }

    /// <summary>
    /// Reads the measured matrix (<c>name=value</c> lines) and returns what is wrong with it: a tier whose count
    /// of met expectations is not the asserted number, and every probe that did not meet its expectation, by id.
    /// </summary>
    public static IReadOnlyList<string> Judge(IEnumerable<string> lines)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in lines)
        {
            int separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator > 0)
            {
                values[line[..separator]] = line[(separator + 1)..];
            }
        }

        var problems = new List<string>();
        foreach ((string tier, int asserted) in Expected)
        {
            string wanted = string.Create(CultureInfo.InvariantCulture, $"{asserted}/{asserted}");
            string met = values.GetValueOrDefault($"probe_{tier}_met") ?? "nothing";
            if (!string.Equals(met, wanted, StringComparison.Ordinal))
            {
                problems.Add($"{tier}: {met} expectations met, {wanted} required");
            }

            foreach (string id in (values.GetValueOrDefault($"probe_{tier}_unmet") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                problems.Add($"{tier} {id}: {values.GetValueOrDefault($"probe_{tier}_{id}") ?? "no result"}");
            }
        }

        return problems;
    }

    /// <summary>
    /// Every digest the harness recorded of the probe it ran that is not the digest of the file G7 published: the
    /// file, the hook control's, and each tier's pinned executable (plan revision 13, row S-P2-12).
    /// </summary>
    public static IReadOnlyList<string> RanOtherProbe(IEnumerable<string> lines, string publishedSha256)
    {
        Dictionary<string, string> values = lines
            .Select(static line => (Line: line, Separator: line.IndexOf('=', StringComparison.Ordinal)))
            .Where(static entry => entry.Separator > 0)
            .GroupBy(static entry => entry.Line[..entry.Separator], StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.Last().Line[(group.Last().Separator + 1)..], StringComparer.Ordinal);
        return [.. RanProbe
            .Where(name => !string.Equals(values.GetValueOrDefault(name), publishedSha256, StringComparison.OrdinalIgnoreCase))
            .Select(name => $"{name} is {values.GetValueOrDefault(name) ?? "missing"}, not G7's probe {publishedSha256}")];
    }

    /// <summary>How Windows classed the machine's networks during the run, as the harness recorded it.</summary>
    public static string Network(IEnumerable<string> lines) =>
        "networks classed '" + (lines.FirstOrDefault(static line => line.StartsWith("probe_network=", StringComparison.Ordinal))?["probe_network=".Length..] ?? "unknown") + "'";

    /// <summary>Compare identities, not just counts. Keep profiles, paths and credential names out of the report.</summary>
    public static string? InventoryProblem(CommandResult before, CommandResult after)
    {
        if (before.ExitCode == 0 && after.ExitCode == 0)
        {
            return null;
        }

        if (before.ExitCode is not (0 or 3) || after.ExitCode is not (0 or 3))
        {
            return $"could not check machine state (exit codes {before.ExitCode} and {after.ExitCode})";
        }

        static HashSet<string> Entries(string text) => text.Split('\n', StringSplitOptions.TrimEntries)
            .Where(static line => line.StartsWith("found ", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        HashSet<string> earlier = Entries(before.Output);
        HashSet<string> later = Entries(after.Output);
        return string.Create(CultureInfo.InvariantCulture, $"a clean machine is required: {earlier.Count} pre-existing items, {later.Except(earlier, StringComparer.Ordinal).Count()} added and {earlier.Except(later, StringComparer.Ordinal).Count()} removed during the matrix; use an isolated Windows profile");
    }

    private static Task<CommandResult> InventoryAsync(GateContext context, string name, CancellationToken cancellationToken) =>
        context.RunAsync(new CommandSpec(ProbePublishStep.ProbePath(context), ["cleanup", "--check"], name) { OmitOutputFromLog = true }, cancellationToken);
}
