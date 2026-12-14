using System.Globalization;

namespace Ag1.Gate.Steps;

/// <summary>
/// G7 for phase 1 (design spec P1.7, AC-1.20): publish <c>ag1s-journal</c> with Native AOT and no warnings,
/// run its self-test, have the native binary verify a journal written by a JIT process, and time its start.
/// </summary>
internal sealed class JournalToolStep : GateStep
{
    private const int TimedRuns = 5;
    private const double MaxMedianStartMilliseconds = 500;

    public override string Id => "G7";

    public override string Title => "AOT ag1s-journal";

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        string publish = Path.Combine(context.PublishDirectory, "Ag1.JournalTool");
        string tool = Path.Combine(publish, "ag1s-journal.exe");
        string sample = Path.Combine(context.GateDirectory, "sample-journal");

        CommandResult published = await context.RunAsync(
            CommandSpec.Dotnet("publish-journaltool", "publish", "src/Ag1.JournalTool/Ag1.JournalTool.csproj", "-c", "Release", "-r", "win-x64", "-o", context.Relative(publish)),
            cancellationToken).ConfigureAwait(false);
        if (published.ExitCode != 0 || published.HasWarningLine || !File.Exists(tool))
        {
            return StepVerdict.Fail($"AOT publish exited {published.ExitCode}{(published.HasWarningLine ? " with warnings" : string.Empty)}");
        }

        CommandResult selfTest = await context.RunAsync(new CommandSpec(tool, ["selftest"], "selftest"), cancellationToken).ConfigureAwait(false);
        if (selfTest.ExitCode != 0)
        {
            return StepVerdict.Fail($"ag1s-journal selftest exited {selfTest.ExitCode}");
        }

        CommandResult written = await context.RunAsync(
            CommandSpec.Dotnet("crashwriter-sample", "run", "--project", "tests/Ag1.CrashWriter", "-c", "Release", "--", "--dir", context.Relative(sample), "--seed", "1", "--batches", "200", "--exit-clean"),
            cancellationToken).ConfigureAwait(false);
        CommandResult verified = await context.RunAsync(new CommandSpec(tool, ["verify", context.Relative(sample)], "verify-sample"), cancellationToken).ConfigureAwait(false);
        if (written.ExitCode != 0 || verified.ExitCode != 0)
        {
            return StepVerdict.Fail($"sample journal: writer exited {written.ExitCode}, native verify exited {verified.ExitCode}");
        }

        double median = await MedianStartAsync(context, tool, cancellationToken).ConfigureAwait(false);
        long size = new FileInfo(tool).Length;
        context.Measurements["aot_binary_bytes"] = size.ToString(CultureInfo.InvariantCulture);
        context.Measurements["aot_median_start_ms"] = median.ToString("F1", CultureInfo.InvariantCulture);
        string detail = string.Create(CultureInfo.InvariantCulture, $"published {size / 1024.0 / 1024.0:F2} MiB, selftest passed, native verify of a JIT-written journal passed, median start {median:F1} ms");
        return median <= MaxMedianStartMilliseconds ? StepVerdict.Pass(detail) : StepVerdict.Fail(detail);
    }

    private static async Task<double> MedianStartAsync(GateContext context, string tool, CancellationToken cancellationToken)
    {
        double[] milliseconds = new double[TimedRuns];
        for (int run = 0; run < TimedRuns; run++)
        {
            CommandResult version = await context.RunAsync(new CommandSpec(tool, ["--version"], "version"), cancellationToken).ConfigureAwait(false);
            milliseconds[run] = version.ExitCode == 0 ? version.Duration.TotalMilliseconds : double.MaxValue;
        }

        Array.Sort(milliseconds);
        return milliseconds[TimedRuns / 2];
    }
}
