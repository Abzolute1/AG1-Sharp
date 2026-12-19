using System.Diagnostics;
using Ag1.Domain.Containment;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Audit 2026-12-02, C5 (blocker B-P4-05): a contained process runs on a window station and desktop of the containers' own, so
/// it does not read what the user's screen shows. Each read is compared with a control: the probe run as the user, outside every
/// container, which reads the same painted colour. No test here sends input to the user's session.
/// </summary>
[Collection(UserSessionObjects.Name)]
public sealed class ScreenTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    [InlineData(ContainmentTier.WriteNet)]
    public async Task A_contained_process_runs_on_a_window_station_and_desktop_of_the_containers_own(ContainmentTier tier)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, tier, fixture.NewSession(), ProbeToolchain.ProbePath, "screen"));

        string desktop = Line(run.Output, "DESKTOP");
        Assert.DoesNotContain("station:WinSta0", desktop, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("desktop:ag1s-", desktop, StringComparison.Ordinal);
        Assert.Contains("station:Service-0x", desktop, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_contained_process_reads_nothing_of_the_painted_screen_that_the_user_reads()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        using PaintedWindow painted = PaintedWindow.Show(0x3c, 0xa7, 0x5e, 416, 304, 112);
        string[] at = ["screen", "--x", painted.Centre.X.ToString(System.Globalization.CultureInfo.InvariantCulture), "--y", painted.Centre.Y.ToString(System.Globalization.CultureInfo.InvariantCulture)];

        await WaitForControlAsync(painted, at);
        RunResult contained = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), ProbeToolchain.ProbePath, at));

        Assert.Equal("PIXEL dc:0 copy:0 colour:" + painted.Colour, Line(await OutsideAsync(at), "PIXEL"));
        Assert.DoesNotContain(painted.Colour, Line(contained.Output, "PIXEL"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_contained_process_cannot_move_back_onto_the_users_window_station_with_the_deny_entry_or_without_it()
    {
        using PaintedWindow painted = PaintedWindow.Show(0x91, 0x2b, 0xd4);
        string[] attach = ["screen", "--attach", "--x", painted.Centre.X.ToString(System.Globalization.CultureInfo.InvariantCulture), "--y", painted.Centre.Y.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        string off;
        await using (ContainmentFixture fixture = await ContainmentFixture.CreateAsync())
        {
            WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
            off = (await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), ProbeToolchain.ProbePath, attach))).Output;
        }

        string on;
        bool before = ContainmentMaintenance.UserStationDenyPresent();
        try
        {
            await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(denyUserStation: true);
            WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
            Assert.True(ContainmentMaintenance.UserStationDenyPresent());
            on = (await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), ProbeToolchain.ProbePath, attach))).Output;
        }
        finally
        {
            if (!before)
            {
                ContainmentMaintenance.RemoveUserStationDeny();
            }
        }

        // Measured 2026-12-03: from its own station a container cannot open WinSta0 for any right, MAXIMUM_ALLOWED included,
        // with the deny entry or without it; the entry is added, read back and removed exactly.
        Assert.Equal(before, ContainmentMaintenance.UserStationDenyPresent());
        foreach (string output in (string[])[off, on])
        {
            Assert.Equal("OPEN WinSta0 0x1:5 0x2:5 0x100:5 0x2000000:5", Line(output, "OPEN"));
            Assert.StartsWith("ATTACH station:5 ", Line(output, "ATTACH"), StringComparison.Ordinal);
            Assert.DoesNotContain(painted.Colour, Line(output, "PIXEL"), StringComparison.Ordinal);
        }
    }

    // CreateWindowEx returns before the desktop compositor finishes revealing the window. Wait only for the
    // outside control. The contained read runs exactly once and a second outside read must still see the colour.
    private static async Task WaitForControlAsync(PaintedWindow painted, string[] at)
    {
        string expected = "PIXEL dc:0 copy:0 colour:" + painted.Colour;
        TimeProvider time = TimeProvider.System;
        long start = time.GetTimestamp();
        string control;
        do
        {
            control = Line(await OutsideAsync(at), "PIXEL");
            if (string.Equals(expected, control, StringComparison.Ordinal))
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), time, Ct);
        }
        while (time.GetElapsedTime(start) < TimeSpan.FromSeconds(10));

        Assert.Fail($"Expected {expected}, got {control}, {painted.TestState()}");
    }

    /// <summary>The probe run as the user, outside every container: the control.</summary>
    internal static async Task<string> OutsideAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo(ProbeToolchain.ProbePath) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        string output = await process.StandardOutput.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        return output;
    }

    internal static string Line(string output, string prefix) =>
        output.Split('\n', StringSplitOptions.TrimEntries).FirstOrDefault(line => line.StartsWith(prefix + " ", StringComparison.Ordinal))
        ?? throw new Xunit.Sdk.XunitException($"No {prefix} line in: {output}");
}
