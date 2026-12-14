using System.Diagnostics;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// The containers' one desktop holds many contained processes at once, and launching leaves nothing behind. Measured 2026-12-03
/// (see <c>SystemResources</c>): one 768 KB desktop ran 600 console tools, 300 Node processes or 400 processes with a window at
/// once; these tests stay far inside that on the 4 MB desktop. They count the handles of the whole test process, so they run
/// on their own, after the parallel test classes (<see cref="ProcessWideCounts"/>).
/// </summary>
[Collection(ProcessWideCounts.Name)]
public sealed class DesktopCapacityTests
{
    private const int AtOnce = 64;
    private const int OneAfterAnother = 50;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sixty_four_contained_processes_run_at_once_on_the_one_desktop()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        Ag1.Domain.Ids.SessionId session = fixture.NewSession();

        // All of one session's container at once, as parallel calls of one turn launch them: they share its scratch directory.
        Task<IContainedProcess>[] launches = [.. Enumerable.Range(0, AtOnce).Select(_ =>
            fixture.Launcher.LaunchAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, session, ProbeToolchain.ProbePath, "hang"), Ct).AsTask())];
        var running = new List<IContainedProcess>();
        try
        {
            // Every launch is waited for and every one that started is ended below, so that a launch that failed is the
            // failure reported, not the folder its started siblings still hold.
            await ((Task)Task.WhenAll(launches)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            foreach (Task<IContainedProcess> launch in launches.Where(static launch => launch.IsCompletedSuccessfully))
            {
                running.Add(await launch);
            }

            await Task.WhenAll(launches);
            string desktop = ContainerDesktop.ForProcess().Name;
            foreach (IContainedProcess process in running)
            {
                using var output = new StreamReader(process.StandardOutput, leaveOpen: true);
                Assert.StartsWith("PID ", await output.ReadLineAsync(Ct), StringComparison.Ordinal);
                Assert.False(process.Completion.IsCompleted);
            }

            Assert.Equal(desktop, ContainerDesktop.ForProcess().Name);
        }
        finally
        {
            foreach (IContainedProcess process in running)
            {
                await process.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task Fifty_launches_one_after_another_leave_no_handle_and_no_second_desktop_behind()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string desktop = ContainerDesktop.ForProcess().Name;
        await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), "cmd.exe", "/c", "exit", "0"));
        int before = HandleCount();

        for (int i = 0; i < OneAfterAnother; i++)
        {
            RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), "cmd.exe", "/c", "exit", "0"));
            Assert.Equal(0, run.Exit.ExitCode);
        }

        // Fifty launches each held a job, a process, a thread and six pipe ends; none of them may still be open. The margin
        // is the runtime's own (thread pool, timers), far below one launch's worth per launch.
        Assert.InRange(HandleCount() - before, int.MinValue, 25);
        Assert.Equal(desktop, ContainerDesktop.ForProcess().Name);
    }

    private static int HandleCount()
    {
        using Process self = Process.GetCurrentProcess();
        return self.HandleCount;
    }
}
