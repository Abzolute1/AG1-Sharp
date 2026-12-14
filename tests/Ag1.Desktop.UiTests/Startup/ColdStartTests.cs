using System.Globalization;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;

namespace Ag1.Desktop.UiTests.Startup;

/// <summary>
/// AC-6.01's cold start (§10.6; plan revision 70, C7): from <c>Process.Start</c> to the main window's
/// <c>Window_WindowOpened</c>, the median of 5 launches against a running Host is 1,500 ms or less. The measurement is
/// written to <c>artifacts/perf/P6-desktop.txt</c> for the exit report.
/// </summary>
[Collection(SerialTiming.Name)]
[Trait(SerialTiming.Trait, SerialTiming.Budget)]
public sealed class ColdStartTests
{
    private const int Runs = 5;
    private const double BudgetMilliseconds = 1_500;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_first_window_opens_within_1500_ms_at_the_median_of_five_launches()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        double[] milliseconds = new double[Runs];
        for (int run = 0; run < Runs; run++)
        {
            await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
            milliseconds[run] = app.Startup.TotalMilliseconds;
            await app.ElementAsync("shell.host-status", Ct);
        }

        Array.Sort(milliseconds);
        double median = milliseconds[Runs / 2];
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "perf");
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(
            Path.Combine(directory, "P6-desktop.txt"),
            string.Create(CultureInfo.InvariantCulture, $"desktop_cold_start_median_ms={median:F1}\ndesktop_cold_start_runs_ms={string.Join(';', milliseconds.Select(static value => value.ToString("F1", CultureInfo.InvariantCulture)))}\n"),
            Ct);
        Assert.True(median <= BudgetMilliseconds, string.Create(CultureInfo.InvariantCulture, $"the first window opened after {median:F1} ms at the median"));
    }
}
