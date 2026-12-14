using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Design spec AC-2.06: a child that ignores every request to stop is gone within two seconds of its
/// wall-clock limit, no process of its job survives, and the job's accounting is journaled.
/// </summary>
public sealed class TimeoutTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tree_that_never_exits_is_gone_within_two_seconds_of_its_limit()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        LaunchRequest request = ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), ProbeToolchain.ProbePath, "hang", "--spawn") with { TimeoutMs = 5_000 };

        IContainedProcess process = await fixture.Launcher.LaunchAsync(request, Ct);
        await using (process)
        {
            (int root, int child) = await ReadTreeAsync(process);
            Assert.True(Processes.IsAlive(root));
            Assert.True(Processes.IsAlive(child));

            // Closing its input and waiting short of the limit changes nothing: it ignores both.
            process.StandardInput.Close();
            fixture.Journal.Clock.Advance(TimeSpan.FromMilliseconds(4_999));
            Assert.False(process.Completion.IsCompleted);
            Assert.True(Processes.IsAlive(root));

            long limitPassed = TimeProvider.System.GetTimestamp();
            fixture.Journal.Clock.Advance(TimeSpan.FromMilliseconds(1));
            ContainedExit exit = await process.Completion;
            TimeSpan took = TimeProvider.System.GetElapsedTime(limitPassed);

            Assert.True(exit.TimedOut);
            Assert.True(took < TimeSpan.FromSeconds(2), $"the tree took {took.TotalMilliseconds:F0} ms to end");
            Assert.False(Processes.IsAlive(root));
            Assert.False(Processes.IsAlive(child));
            // The job held the two probes and the console hosts the system started for them.
            Assert.True(exit.TotalProcesses >= 2, $"only {exit.TotalProcesses} processes were in the job");
            Assert.Equal(new ContainmentExited(root, exit.ExitCode, TimedOut: true, exit.PeakJobMemoryBytes, exit.TotalProcesses), await LastExitAsync(fixture, grant));
        }
    }

    [Fact]
    public async Task Letting_go_of_a_running_tree_ends_it_and_records_that()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        LaunchRequest request = ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), ProbeToolchain.ProbePath, "hang", "--spawn");

        IContainedProcess process = await fixture.Launcher.LaunchAsync(request, Ct);
        (int root, int child) = await ReadTreeAsync(process);
        await process.DisposeAsync();

        Assert.False(Processes.IsAlive(root));
        Assert.False(Processes.IsAlive(child));
        Assert.True((await LastExitAsync(fixture, grant)).TimedOut);
    }

    [Fact]
    public async Task A_child_that_exits_by_itself_takes_its_descendants_with_it()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), ProbeToolchain.ProbePath, "hang", "--spawn", "--exit", "3"));

        Assert.True(run.Exit.ExitCode == 3, $"exit {run.Exit.ExitCode}: {run.Output} {run.Error}");
        Assert.False(run.Exit.TimedOut);
        Assert.True(run.Exit.TotalProcesses >= 2, $"only {run.Exit.TotalProcesses} processes were in the job");
        int left = int.Parse(run.Lines.Single(static line => line.StartsWith("CHILD ", StringComparison.Ordinal))[6..], CultureInfo.InvariantCulture);
        Assert.False(Processes.IsAlive(left));
    }

    [Fact]
    public async Task The_process_and_the_job_are_closed_before_the_exit_is_journaled()
    {
        // §7.8 step 8 (revision 13, row D-P4-27): terminate, wait, close handles, then append containment.exited.
        var native = new InterceptingNative();
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(native);
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        (bool Job, bool Process)? closedWhenJournaled = null;
        var journal = new ObservingJournal(fixture.Record, () => closedWhenJournaled = (native.LastJob!.IsClosed, native.LastProcess!.Process.IsClosed));
        var launcher = new AppContainerLauncher(fixture.Options, journal, fixture.Journal.Clock, native);

        IContainedProcess process = await launcher.LaunchAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), ProbeToolchain.ProbePath, "hang", "--spawn", "--exit", "3"), Ct);
        await using (process)
        {
            ContainedExit exit = await process.Completion;

            Assert.Equal(3, exit.ExitCode);
            Assert.Equal((true, true), closedWhenJournaled);
            Assert.Equal(new ContainmentExited(process.Receipt.Pid, 3, TimedOut: false, exit.PeakJobMemoryBytes, exit.TotalProcesses), await LastExitAsync(fixture, grant));
        }
    }

    private static async Task<(int Root, int Child)> ReadTreeAsync(IContainedProcess process)
    {
        using var output = new StreamReader(process.StandardOutput, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 256, leaveOpen: true);
        string root = (await output.ReadLineAsync(Ct))!;
        string child = (await output.ReadLineAsync(Ct))!;
        Assert.StartsWith("PID ", root, StringComparison.Ordinal);
        Assert.StartsWith("CHILD ", child, StringComparison.Ordinal);
        return (int.Parse(root[4..], CultureInfo.InvariantCulture), int.Parse(child[6..], CultureInfo.InvariantCulture));
    }

    private static async Task<ContainmentExited> LastExitAsync(ContainmentFixture fixture, WorkspaceGrant grant)
    {
        await using JournalReader reader = fixture.Journal.OpenReader();
        IReadOnlyList<JournalEvent> events = await reader.ReadStreamAsync(StreamId.ForWorkspace(grant.WorkspaceId), new StreamVersion(0), JournalReader.MaxPageSize, Ct);
        JournalEvent last = events[^1];
        return (ContainmentExited)EventRegistry.Decode(last.Type, last.SchemaVersion, last.Payload.Span);
    }
}
