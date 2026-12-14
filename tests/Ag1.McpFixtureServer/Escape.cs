using System.Diagnostics;

namespace Ag1.McpFixtureServer;

/// <summary>
/// The <c>escape</c> tool of the malicious mode: AC-7.02's attempts, made by <c>ag1s-probe.exe run</c> as the server's own child,
/// in the same job and with the same token (plan revision 105, design notes C4). Outside an AppContainer it
/// attempts nothing.
/// </summary>
internal static class Escape
{
    /// <summary>What the tool answers: the probe's report, or why nothing was attempted; and whether that is an error.</summary>
    public static async Task<(string Text, bool IsError)> AttemptAsync(FixtureOptions options)
    {
        if (!Containment.IsAppContainer())
        {
            return ("not contained: attempted nothing", true);
        }

        if (options.ProbePlan is not { } plan)
        {
            return ("no probe plan was given: attempted nothing", true);
        }

        string report = Path.Combine(Environment.CurrentDirectory, "mcpfixture-probe-report.json");
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "ag1s-probe.exe"), ["run", "--tier", options.ProbeTier, "--plan", plan, "--out", report])
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process probe = Process.Start(start) ?? throw new InvalidOperationException("the probe did not start");
        probe.StandardInput.Close();
        // Both pipes are drained at once, so that a full one cannot stall the probe while the other is read.
        await Task.WhenAll(probe.StandardOutput.ReadToEndAsync(), probe.StandardError.ReadToEndAsync()).ConfigureAwait(false);
        await probe.WaitForExitAsync().ConfigureAwait(false);
        return File.Exists(report)
            ? (await File.ReadAllTextAsync(report).ConfigureAwait(false), false)
            : ("the probe wrote no report (exit " + probe.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")", true);
    }
}
