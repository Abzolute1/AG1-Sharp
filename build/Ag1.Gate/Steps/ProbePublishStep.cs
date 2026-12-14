using System.Globalization;

namespace Ag1.Gate.Steps;

/// <summary>
/// G7 for phase 2 (design spec AC-2.11): publish <c>ag1s-probe</c> with Native AOT and no warnings. The
/// published binary is what the containment-probe step asks about the state of the machine afterwards.
/// </summary>
internal sealed class ProbePublishStep : GateStep
{
    public override string Id => "G7";

    public override string Title => "AOT ag1s-probe";

    /// <summary>Where the step publishes the probe.</summary>
    public static string ProbePath(GateContext context) => Path.Combine(context.PublishDirectory, "Ag1.Probe", "ag1s-probe.exe");

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        string probe = ProbePath(context);
        CommandResult published = await context.RunAsync(
            CommandSpec.Dotnet("publish-probe", "publish", "src/Ag1.Probe/Ag1.Probe.csproj", "-c", "Release", "-r", "win-x64", "-o", context.Relative(Path.GetDirectoryName(probe)!)),
            cancellationToken).ConfigureAwait(false);
        if (published.ExitCode != 0 || published.HasWarningLine || !File.Exists(probe))
        {
            return StepVerdict.Fail($"AOT publish exited {published.ExitCode}{(published.HasWarningLine ? " with warnings" : string.Empty)}");
        }

        long size = new FileInfo(probe).Length;
        context.Measurements["probe_binary_bytes"] = size.ToString(CultureInfo.InvariantCulture);
        return StepVerdict.Pass(string.Create(CultureInfo.InvariantCulture, $"published {size / 1024.0 / 1024.0:F2} MiB, 0 warnings"));
    }
}
