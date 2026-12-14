using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Host.Logging;
using Ag1.Host.Sandboxes;
using Ag1.Journal;
using Ag1.Security.Windows.Profiles;
using Ag1.Testing.Containment;
using Ag1.Testing.Journals;

namespace Ag1.Host.Tests.Sandboxes;

/// <summary>
/// How much room Windows has left for new sandboxes, as <c>host.status</c> reports it, and the Host's launcher with an eye on it
/// (2026-12-03). Windows is stood in for: nothing here starts a container.
/// </summary>
public sealed class SandboxRoomTests : IAsyncDisposable
{
    private readonly TempJournal _journal = TempJournal.Create();
    private readonly string _logs = Directory.CreateTempSubdirectory("ag1s-sandbox-room-").FullName;
    private JournalWriter? _writer;
    private HostLog? _log;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Room_to_spare_is_ok_and_says_nothing_to_the_person()
    {
        HostSandboxesBody unknown = SandboxRoom.Describe(reading: null, refused: false);
        HostSandboxesBody few = SandboxRoom.Describe(new SandboxTableReading(AppContainerTable.WarnAt - 1, 12), refused: false);

        Assert.Equal((HostSandboxStates.Ok, null, null, (string?)null), (unknown.State, unknown.Entries, unknown.Own, unknown.Detail));
        Assert.Equal((HostSandboxStates.Ok, AppContainerTable.WarnAt - 1, 12, (string?)null), (few.State, few.Entries, few.Own, few.Detail));
        Assert.Equal(AppContainerTable.WarnAt, few.WarnAt);
    }

    [Fact]
    public void Many_sandboxes_since_sign_in_warn_well_before_the_measured_wall_and_say_what_frees_them()
    {
        HostSandboxesBody many = SandboxRoom.Describe(new SandboxTableReading(AppContainerTable.WarnAt, 40), refused: false);

        Assert.True(AppContainerTable.WarnAt <= AppContainerTable.MeasuredFull * 3 / 4);
        Assert.Equal(HostSandboxStates.Many, many.State);
        Assert.Contains("opened many folders since you last signed in to Windows", many.Detail, StringComparison.Ordinal);
        Assert.Contains("40 of them for AG1 Sharp", many.Detail, StringComparison.Ordinal);
        Assert.Contains("Signing out of Windows and back in, or restarting, frees them", many.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_launch_refused_for_want_of_room_is_logged_with_the_figures_and_the_state_is_full_from_then_on()
    {
        SandboxRoom room = await RoomAsync(new Refusing(ErrorCodes.ContainmentNoRoomForNewSandbox), new SandboxTableReading(2_239, 7));
        Assert.Equal(HostSandboxStates.Many, (await room.StatusAsync(Ct)).State);

        ContainmentException refused = await Assert.ThrowsAsync<ContainmentException>(async () => await room.LaunchAsync(Request(), Ct));

        Assert.Equal(ErrorCodes.ContainmentNoRoomForNewSandbox, refused.Code);
        HostSandboxesBody status = await room.StatusAsync(Ct);
        Assert.Equal((HostSandboxStates.Full, 2_239, 7), (status.State, status.Entries, status.Own));
        Assert.Contains("cannot run commands", status.Detail, StringComparison.Ordinal);
        string log = await LogAsync();
        Assert.Contains("Windows has no room for a new sandbox", log, StringComparison.Ordinal);
        Assert.Contains("2239 have run in this sign-in, 7 of them AG1 Sharp's", log, StringComparison.Ordinal);
        Assert.Contains("AG1-CNT-012", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_launch_out_of_other_resources_is_logged_but_does_not_call_the_table_full()
    {
        SandboxRoom room = await RoomAsync(new Refusing(ErrorCodes.ContainmentResourcesExhausted), new SandboxTableReading(30, 2));

        await Assert.ThrowsAsync<ContainmentException>(async () => await room.LaunchAsync(Request(), Ct));

        Assert.Equal(HostSandboxStates.Ok, (await room.StatusAsync(Ct)).State);
        Assert.Contains("out of resources", await LogAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Host_status_carries_the_room_windows_has_left_read_from_the_real_table()
    {
        await using Support.HostBench bench = await Support.HostBench.StartAsync();
        Support.TestClient client = await bench.ConnectAsync();

        HostStatusBody status = await client.StatusAsync();

        HostSandboxesBody sandboxes = Assert.IsType<HostSandboxesBody>(status.Sandboxes);
        Assert.True(sandboxes.Entries > 0, "Windows' own packaged apps run in containers, so a signed-in session has some");
        Assert.Equal(0, sandboxes.Own);
        Assert.Equal(AppContainerTable.WarnAt, sandboxes.WarnAt);
        Assert.Equal(sandboxes.Entries >= AppContainerTable.WarnAt ? HostSandboxStates.Many : HostSandboxStates.Ok, sandboxes.State);
    }

    public async ValueTask DisposeAsync()
    {
        if (_writer is not null)
        {
            await _writer.DisposeAsync();
        }

        _log?.Dispose();
        _journal.Dispose();
        Directory.Delete(_logs, recursive: true);
    }

    private static LaunchRequest Request() => new(ContainmentTier.Write, new WorkspaceId(0x51), new SessionId(0x52), "cmd.exe", [], 60_000);

    private async Task<SandboxRoom> RoomAsync(IContainmentLauncher inner, SandboxTableReading reading)
    {
        _writer = await _journal.OpenWriterAsync();
        _log = HostLog.Open(_logs, Redactor.Shared, TimeProvider.System);
        return new SandboxRoom(inner, _writer.Reader, NoContainers.Instance, _log, TimeProvider.System) { ReadTable = _ => reading };
    }

    /// <summary>The Host's log as written: closed first, so that every line is in the file.</summary>
    private async Task<string> LogAsync()
    {
        _log?.Dispose();
        _log = null;
        return await File.ReadAllTextAsync(Path.Combine(_logs, HostEnvironment.LogFileName), Ct);
    }

    private sealed class Refusing(ErrorCode code) : IContainmentLauncher
    {
        public ValueTask<IContainedProcess> LaunchAsync(LaunchRequest request, CancellationToken cancellationToken) =>
            throw new ContainmentException(code, "refused");
    }
}
