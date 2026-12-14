using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Host.Tests.ToolHosts.Support;
using Ag1.Host.ToolHosts;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.ToolHosts;

/// <summary>
/// 2026-12-11: a 2 GiB workspace's content revision took 124 to 194 s on a busy machine against the Host's 120 s wait, so a check, a
/// goal's start or its completion would fail with the tool host stopped. The Host now waits while the tool host says how far it has
/// read: a revision that keeps progressing is answered however long it takes, up to a ceiling; one that says nothing for the whole
/// wait is stopped as before. Measured on a fake clock, so the machine's load plays no part.
/// </summary>
public sealed class RevisionWaitTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_revision_that_keeps_saying_how_far_it_has_read_is_answered_long_past_the_silence_limit()
    {
        (FakeTimeProvider time, PipedLauncher launcher, ToolHostConnection connection, SemaphoreSlim heard) = await StartAsync();
        await using ToolHostConnection owned = connection;
        Task<WorkspaceRevision> asking = connection.GetWorkspaceRevisionAsync(WorkspaceRevisionMode.Content);
        Envelope request = await launcher.Process!.ReceiveAsync();

        for (int step = 1; step <= 5; step++)
        {
            await launcher.Process.SendAsync(Progress(request.Id, step));
            await heard.WaitAsync(Ct);
            time.Advance(TimeSpan.FromSeconds(100));
            Assert.False(asking.IsCompleted);
        }

        Sha256Digest revision = Sha256Digest.Compute("revision"u8);
        await launcher.Process.SendAsync(new Envelope(EnvelopeKind.Response, request.Id, ToolHostMethods.WorkspaceRevision, IpcBody.Encode(new WorkspaceRevisionResultBody(revision, 200_000, 2_147_400_000))));

        Assert.Equal(new WorkspaceRevision(revision, 200_000, 2_147_400_000), await asking.WaitAsync(Ct));
        Assert.False(connection.HasExited);
    }

    [Fact]
    public async Task A_revision_that_says_nothing_for_the_silence_limit_is_stopped_even_after_progress()
    {
        (FakeTimeProvider time, PipedLauncher launcher, ToolHostConnection connection, SemaphoreSlim heard) = await StartAsync(stopped: true);
        Task<WorkspaceRevision> asking = connection.GetWorkspaceRevisionAsync(WorkspaceRevisionMode.Content);
        Envelope request = await launcher.Process!.ReceiveAsync();
        await launcher.Process.SendAsync(Progress(request.Id, 1));
        await heard.WaitAsync(Ct);

        // The next wait starts once the progress is taken, so it ends no sooner than a whole silence later, and no later than two.
        TimeSpan moved = await AdvanceUntilAsync(time, launcher.Process, 2 * ToolHostConnection.RevisionSilence);
        Assert.InRange(moved, ToolHostConnection.RevisionSilence, 2 * ToolHostConnection.RevisionSilence);

        ToolException failed = await Assert.ThrowsAsync<ToolException>(() => asking.WaitAsync(Ct));
        Assert.Equal((ErrorCodes.ToolHostFailed, "The tool host did not report the workspace revision in time and was stopped."), (failed.Code, failed.Message));
    }

    [Fact]
    public async Task A_manifest_that_progresses_without_end_is_stopped_at_the_ceiling()
    {
        (FakeTimeProvider time, PipedLauncher launcher, ToolHostConnection connection, SemaphoreSlim heard) = await StartAsync(stopped: true);
        Task<WorkspaceManifest> asking = connection.GetWorkspaceManifestAsync(["**/*.cs"]);
        Envelope request = await launcher.Process!.ReceiveAsync();
        TimeSpan step = TimeSpan.FromSeconds(100);
        TimeSpan passed = TimeSpan.Zero;
        while (passed + step < ToolHostConnection.RevisionCeiling)
        {
            await launcher.Process.SendAsync(Progress(request.Id, 1));
            await heard.WaitAsync(Ct);
            time.Advance(step);
            passed += step;
            Assert.False(asking.IsCompleted);
        }

        await AdvanceUntilAsync(time, launcher.Process, ToolHostConnection.RevisionSilence);
        ToolException failed = await Assert.ThrowsAsync<ToolException>(() => asking.WaitAsync(Ct));
        Assert.Equal(ErrorCodes.ToolHostFailed, failed.Code);
    }

    private static Envelope Progress(ulong id, long files) =>
        new(EnvelopeKind.Event, id, ToolHostMethods.WorkspaceProgress, IpcBody.Encode(new WorkspaceProgressBody(files * 1_000, files * 10_000_000)));

    /// <summary>
    /// Moves the clock on a second at a time, at most <paramref name="most"/>, until the Host has stopped the tool host; returns how far
    /// it moved the clock before the stop was seen.
    /// </summary>
    private static async Task<TimeSpan> AdvanceUntilAsync(FakeTimeProvider time, PipedProcess process, TimeSpan most)
    {
        TimeSpan moved = TimeSpan.Zero;
        for (; moved <= most && !process.DisposalStarted.IsCompleted; moved += TimeSpan.FromSeconds(1))
        {
            time.Advance(TimeSpan.FromSeconds(1));
            await Task.Yield();
        }

        await process.DisposalStarted.WaitAsync(Ct);
        time.Advance(ToolHostConnection.CancelGrace);
        return moved;
    }

    /// <summary>
    /// A connection on a piped tool host. One the Host will stop gets a cleanup that never ends, as in <see cref="ToolHostTimeoutTests"/>:
    /// the pipes then stay as they were, and the Host's own stop is what the test sees.
    /// </summary>
    private static async Task<(FakeTimeProvider Time, PipedLauncher Launcher, ToolHostConnection Connection, SemaphoreSlim Heard)> StartAsync(bool stopped = false)
    {
        var time = new FakeTimeProvider(TestClock.Start);
        Task? cleanup = stopped ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task : null;
        var launcher = new PipedLauncher(request => new PipedProcess(request, cleanup));
        var request = new LaunchRequest(ContainmentTier.ReadOnly, new WorkspaceId(0x61), new SessionId(0x61), "ag1s-toolhost.exe", [], 60_000);
        Task<ToolHostConnection> starting = ToolHostConnection.StartAsync(launcher, request, new SeededRandomSource(61), time, "test-host", egress: null, Ct);
        await launcher.Process!.HandshakeAsync();
        ToolHostConnection connection = await starting;
        var heard = new SemaphoreSlim(0);
        connection.Progressed = _ => heard.Release();
        return (time, launcher, connection, heard);
    }
}
