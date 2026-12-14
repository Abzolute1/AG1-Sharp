using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Journal;

/// <summary>The port through which the containment adapter records grants and launches (journal schema 2).</summary>
public sealed class ContainmentJournalTests : OpenJournalTest
{
    private static readonly WorkspaceId Workspace = new(0x61);
    private static readonly WorkspaceGrant Grant = new(
        Workspace,
        @"C:\work\repo",
        0xcafef00dUL,
        0xbeef,
        WorkspaceEvents.ReadSid,
        WorkspaceEvents.WriteSid,
        CapabilityNames.Profile(Workspace),
        WorkspaceEvents.Sddl);

    private static readonly LaunchRequest Request = new(ContainmentTier.ReadOnly, Workspace, new SessionId(9), "cmd.exe", ["/c", "ver"], 5_000);

    [Fact]
    public async Task Grants_and_revokes_are_recorded_and_the_active_lists_follow()
    {
        await using var journal = new ContainmentJournal(Writer, Writer.Reader, Journal.Ids);
        var toolchain = new ToolchainGrant(Workspace, WorkspaceEvents.ToolchainPath, WorkspaceEvents.ToolchainSid, WorkspaceEvents.Sddl);

        Assert.Empty(await journal.ActiveWorkspaceGrantsAsync(Ct));
        await journal.WorkspaceGrantedAsync(Grant, [], hardLinkedFiles: 0, consumption: null, Ct);
        await journal.ToolchainGrantedAsync(toolchain, [], consumption: null, Ct);

        Assert.Equal(Grant, Assert.Single(await journal.ActiveWorkspaceGrantsAsync(Ct)));
        Assert.Equal(toolchain, Assert.Single(await journal.ActiveToolchainGrantsAsync(Ct)));

        await journal.ToolchainRevokedAsync(toolchain, Workspace, consumption: null, Ct);
        await journal.WorkspaceRevokedAsync(Workspace, Ct);

        Assert.Empty(await journal.ActiveWorkspaceGrantsAsync(Ct));
        Assert.Empty(await journal.ActiveToolchainGrantsAsync(Ct));
        Assert.Equal(
            [EventTypes.WorkspaceGranted, EventTypes.ToolchainGranted, EventTypes.ToolchainRevoked, EventTypes.WorkspaceRevoked],
            (await StreamAsync()).Select(static e => e.Type),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_grant_is_pending_until_it_is_verified_and_its_traverse_folders_are_recorded_with_it()
    {
        // Audit 2026-12-02, C7 and W: the grant is journaled before the access list changes and proven after.
        await using var journal = new ContainmentJournal(Writer, Writer.Reader, Journal.Ids);
        await journal.WorkspaceGrantedAsync(Grant, [@"C:\work"], hardLinkedFiles: 3, consumption: null, Ct);

        Assert.Equal(Grant, Assert.Single(await journal.PendingWorkspaceGrantsAsync(Ct)));
        Assert.Equal(Grant, Assert.Single(await journal.ActiveWorkspaceGrantsAsync(Ct)));

        await journal.WorkspaceVerifiedAsync(Grant, Ct);

        Assert.Empty(await journal.PendingWorkspaceGrantsAsync(Ct));
        Assert.Equal(Grant, Assert.Single(await journal.ActiveWorkspaceGrantsAsync(Ct)));
        IReadOnlyList<JournalEvent> events = await StreamAsync();
        var pending = (WorkspaceGranted)EventRegistry.Decode(events[0].Type, events[0].SchemaVersion, events[0].Payload.Span);
        var verified = (WorkspaceGranted)EventRegistry.Decode(events[1].Type, events[1].SchemaVersion, events[1].Payload.Span);
        Assert.Equal((WorkspaceGranted.Pending, 3), (pending.Stage, pending.HardLinkedFiles));
        Assert.Equal([@"C:\work"], pending.TraverseFolders!);
        Assert.Equal((WorkspaceGranted.Verified, (IReadOnlyList<string>?)null), (verified.Stage, verified.TraverseFolders));
    }

    [Fact]
    public async Task A_verification_of_a_grant_that_is_not_there_or_is_another_is_refused()
    {
        await using var journal = new ContainmentJournal(Writer, Writer.Reader, Journal.Ids);

        await Assert.ThrowsAsync<JournalException>(async () => await journal.WorkspaceVerifiedAsync(Grant, Ct));

        await journal.WorkspaceGrantedAsync(Grant, [], hardLinkedFiles: 0, consumption: null, Ct);
        await Assert.ThrowsAsync<JournalException>(async () => await journal.WorkspaceVerifiedAsync(Grant with { RootPath = @"C:\elsewhere" }, Ct));
        Assert.Equal(Grant, Assert.Single(await journal.PendingWorkspaceGrantsAsync(Ct)));
    }

    [Fact]
    public async Task A_launch_is_recorded_with_its_readback_and_its_exit_names_it_as_the_cause()
    {
        await using var journal = new ContainmentJournal(Writer, Writer.Reader, Journal.Ids);
        await journal.WorkspaceGrantedAsync(Grant, [], hardLinkedFiles: 0, consumption: null, Ct);
        LaunchReceipt receipt = Receipt(pid: 700);

        EventId launched = await journal.LaunchedAsync(Request, receipt, Ct);
        await journal.ExitedAsync(Workspace, launched, receipt.Pid, new ContainedExit(3, TimedOut: false, 1 << 20, 2), Ct);

        IReadOnlyList<JournalEvent> events = await StreamAsync();
        Assert.Equal(launched, events[1].Id);
        Assert.Null(events[1].CausationId);
        Assert.Equal(
            new ContainmentLaunched(
                Request.SessionId, 700, ContainmentTier.ReadOnly, receipt.TokenFacts.CapabilitySids, receipt.JobLimitsReadBack, receipt.ExecutablePath, receipt.ExecutableSha256,
                ExecutableVolumeSerial: "00000000c0dec0de", ExecutableFileId: "000000000000000000000000000e5e00", ExecutableSize: 289_792),
            EventRegistry.Decode(events[1].Type, events[1].SchemaVersion, events[1].Payload.Span));
        Assert.Equal(launched, events[2].CausationId);
        Assert.Equal(
            new ContainmentExited(700, 3, TimedOut: false, 1 << 20, 2),
            EventRegistry.Decode(events[2].Type, events[2].SchemaVersion, events[2].Payload.Span));
    }

    [Fact]
    public async Task Two_recorders_of_the_same_workspace_never_lose_an_event()
    {
        await using var first = new ContainmentJournal(Writer, Writer.Reader, Journal.Ids);
        await using var second = new ContainmentJournal(Writer, Writer.Reader, Journal.Ids);
        await first.WorkspaceGrantedAsync(Grant, [], hardLinkedFiles: 0, consumption: null, Ct);

        Task<EventId>[] launches =
        [
            .. Enumerable.Range(0, 20).Select(i => first.LaunchedAsync(Request, Receipt(1000 + i), Ct).AsTask()),
            .. Enumerable.Range(0, 20).Select(i => second.LaunchedAsync(Request, Receipt(2000 + i), Ct).AsTask()),
        ];
        EventId[] ids = await Task.WhenAll(launches);

        IReadOnlyList<JournalEvent> events = await StreamAsync();
        Assert.Equal(41, events.Count);
        Assert.Equal(ids.Select(static id => id.Value).Order(), events.Skip(1).Select(static e => e.Id.Value).Order());
        Assert.Equal(Enumerable.Range(1, 41).Select(static i => (long)i), events.Select(static e => e.StreamSeq));
    }

    private static LaunchReceipt Receipt(int pid) => new(
        pid,
        JobLimits.For(ResourceCaps.DefaultFor(ContainmentTier.ReadOnly)),
        new TokenFacts(IsAppContainer: true, "S-1-15-2-1", [WorkspaceEvents.ReadSid, WorkspaceEvents.ToolchainSid], InJob: true, IsElevated: false),
        Sha256Digest.Compute("exe"u8),
        @"C:\Windows\System32\cmd.exe")
    {
        ExecutableVolumeSerial = 0xc0dec0deUL,
        ExecutableFileId = 0xe5e00,
        ExecutableSize = 289_792,
    };

    private async Task<IReadOnlyList<JournalEvent>> StreamAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ReadStreamAsync(StreamId.ForWorkspace(Workspace), new StreamVersion(0), JournalReader.MaxPageSize, Ct);
    }
}
