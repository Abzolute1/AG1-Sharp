using System.Globalization;

namespace Ag1.Gate.Steps;

/// <summary>
/// G7 for phase 3 (design spec AC-3.16): publish <c>ag1s</c>, <c>ag1s-host</c> and <c>ag1s-toolhost</c> with
/// Native AOT and no warnings, into the layout they are installed in — the client and the Host side by side,
/// and the executables that run inside containers in <c>contained</c> below them — and time the client's start.
/// </summary>
internal sealed class ClientPublishStep : GateStep
{
    private const int TimedRuns = 5;
    private const double MaxMedianStartMilliseconds = 500;

    private static readonly (string Project, string Folder, string Executable)[] Published =
    [
        ("src/Ag1.Cli/Ag1.Cli.csproj", string.Empty, "ag1s.exe"),
        ("src/Ag1.Host/Ag1.Host.csproj", string.Empty, "ag1s-host.exe"),
        ("src/Ag1.ToolHost/Ag1.ToolHost.csproj", "contained", "ag1s-toolhost.exe"),
    ];

    public override string Id => "G7";

    public override string Title => "AOT ag1s, ag1s-host, ag1s-toolhost";

    /// <summary>The directory the three executables are published to, laid out as an installation.</summary>
    public static string InstallDirectory(GateContext context) => Path.Combine(context.PublishDirectory, "ag1s");

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        string install = InstallDirectory(context);
        var sizes = new List<string>();
        foreach ((string project, string folder, string executable) in Published)
        {
            string output = Path.Combine(install, folder);
            CommandResult published = await context.RunAsync(
                CommandSpec.Dotnet("publish-" + Path.GetFileNameWithoutExtension(executable), "publish", project, "-c", "Release", "-r", "win-x64", "-o", context.Relative(output)),
                cancellationToken).ConfigureAwait(false);
            if (published.ExitCode != 0 || published.HasWarningLine || !File.Exists(Path.Combine(output, executable)))
            {
                return StepVerdict.Fail($"AOT publish of {executable} exited {published.ExitCode}{(published.HasWarningLine ? " with warnings" : string.Empty)}");
            }

            long size = new FileInfo(Path.Combine(output, executable)).Length;
            context.Measurements[Path.GetFileNameWithoutExtension(executable) + "_binary_bytes"] = size.ToString(CultureInfo.InvariantCulture);
            sizes.Add(string.Create(CultureInfo.InvariantCulture, $"{executable} {size / 1024.0 / 1024.0:F2} MiB"));
        }

        // The probe that verifies a workspace grant runs inside a container too, so it is installed with the tool host.
        string probe = ProbePublishStep.ProbePath(context);
        if (!File.Exists(probe))
        {
            return StepVerdict.Fail("the probe was not published before this step");
        }

        File.Copy(probe, Path.Combine(install, "contained", "ag1s-probe.exe"), overwrite: true);

        // The bundled skills ship beside the executables, so that the payload's manifest covers each of their files (skills of 2026-12-10).
        int bundled = BundledSkills.Copy(context.RepositoryRoot, install);
        double median = await MedianStartAsync(context, Path.Combine(install, "ag1s.exe"), cancellationToken).ConfigureAwait(false);
        context.Measurements["ag1s_median_start_ms"] = median.ToString("F1", CultureInfo.InvariantCulture);
        string detail = string.Create(CultureInfo.InvariantCulture, $"published {string.Join(", ", sizes)}, 0 warnings, {bundled} bundled skills; ag1s --version median start {median:F1} ms");
        return median <= MaxMedianStartMilliseconds ? StepVerdict.Pass(detail) : StepVerdict.Fail(detail);
    }

    private static async Task<double> MedianStartAsync(GateContext context, string client, CancellationToken cancellationToken)
    {
        double[] milliseconds = new double[TimedRuns];
        for (int run = 0; run < TimedRuns; run++)
        {
            CommandResult version = await context.RunAsync(new CommandSpec(client, ["--version"], "ag1s-version"), cancellationToken).ConfigureAwait(false);
            milliseconds[run] = version.ExitCode == 0 ? version.Duration.TotalMilliseconds : double.MaxValue;
        }

        Array.Sort(milliseconds);
        return milliseconds[TimedRuns / 2];
    }
}
