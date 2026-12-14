using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The workspace-stream rules of journal schema 2 (design spec P2.4 contract 8). Every refusal leaves the
/// journal exactly as it was.
/// </summary>
public sealed class WorkspaceProjectionTests : OpenJournalTest
{
    private static readonly WorkspaceId Workspace = new(0x51);
    private static readonly WorkspaceId Other = new(0x52);

    public static TheoryData<string> MalformedGrants =>
        ["rootPath", "preGrantSddl", "volumeSerial", "volumeSerialCase", "fileId", "readSid", "writeSid", "sameSid", "profileName"];

    [Fact]
    public async Task Granting_inserts_an_active_grant()
    {
        AppendReceipt receipt = await AppendAsync(Workspace, WorkspaceEvents.Granted(Workspace));

        WorkspaceGrantRow row = (await FindAsync(Workspace))!;
        Assert.Equal(GrantState.Active, row.State);
        Assert.Equal(receipt.FirstSeq, row.GrantedSeq);
        Assert.Null(row.RevokedSeq);
        WorkspaceGrant grant = row.ToGrant();
        Assert.Equal(Workspace, grant.WorkspaceId);
        Assert.Equal(@"C:\work\repo", grant.RootPath);
        Assert.Equal(0xcafef00dUL, grant.VolumeSerial);
        Assert.Equal((UInt128)0xbeef, grant.FileId);
        Assert.Equal(WorkspaceEvents.ReadSid, grant.ReadSid);
        Assert.Equal(WorkspaceEvents.WriteSid, grant.WriteSid);
        Assert.Equal("ag1s.ws.00000000000000000000000000000051", grant.ProfileName);
        Assert.Equal(WorkspaceEvents.Sddl, grant.PreGrantSddl);
    }

    [Fact]
    public async Task A_workspace_is_granted_once_even_after_it_was_revoked()
    {
        await AppendAsync(Workspace, WorkspaceEvents.Granted(Workspace));

        await RejectedAsync(ErrorCodes.EntityAlreadyExists, Workspace, WorkspaceEvents.Granted(Workspace));
        await AppendAsync(Workspace, new WorkspaceRevoked());
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, Workspace, WorkspaceEvents.Granted(Workspace));
    }

    [Theory]
    [MemberData(nameof(MalformedGrants))]
    public async Task A_malformed_grant_is_refused(string field)
    {
        WorkspaceGranted good = WorkspaceEvents.Granted(Workspace);
        WorkspaceGranted bad = field switch
        {
            "rootPath" => good with { RootPath = string.Empty },
            "preGrantSddl" => good with { PreGrantSddl = string.Empty },
            "volumeSerial" => good with { VolumeSerial = "cafef00d" },
            "volumeSerialCase" => good with { VolumeSerial = "00000000CAFEF00D" },
            "fileId" => good with { FileId = "beef" },
            "readSid" => good with { ReadSid = "S-1-5-32-544" },
            "writeSid" => good with { WriteSid = "S-1-15-3-" },
            "sameSid" => good with { WriteSid = good.ReadSid },
            _ => good with { ProfileName = CapabilityNames.Profile(Other) },
        };

        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, bad);
        Assert.Null(await FindAsync(Workspace));
    }

    [Fact]
    public async Task Revoking_ends_the_grant_exactly_once()
    {
        await RejectedAsync(ErrorCodes.PreconditionViolated, Workspace, new WorkspaceRevoked());
        await AppendAsync(Workspace, WorkspaceEvents.Granted(Workspace));

        AppendReceipt revoked = await AppendAsync(Workspace, new WorkspaceRevoked());

        WorkspaceGrantRow row = (await FindAsync(Workspace))!;
        Assert.Equal(GrantState.Revoked, row.State);
        Assert.Equal(revoked.FirstSeq, row.RevokedSeq);
        await RejectedAsync(ErrorCodes.PreconditionViolated, Workspace, new WorkspaceRevoked());
    }

    [Fact]
    public async Task A_toolchain_directory_has_at_most_one_active_grant_and_can_be_granted_again_after_a_revoke()
    {
        var granted = new ToolchainGranted(WorkspaceEvents.ToolchainPath, WorkspaceEvents.ToolchainSid, WorkspaceEvents.Sddl);
        await AppendAsync(Workspace, WorkspaceEvents.Granted(Workspace));
        await AppendAsync(Other, WorkspaceEvents.Granted(Other));

        AppendReceipt first = await AppendAsync(Workspace, granted);
        await RejectedAsync(ErrorCodes.PreconditionViolated, Workspace, granted);
        await RejectedAsync(ErrorCodes.PreconditionViolated, Other, granted);
        AppendReceipt revoked = await AppendAsync(Workspace, new ToolchainRevoked(WorkspaceEvents.ToolchainPath));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Workspace, new ToolchainRevoked(WorkspaceEvents.ToolchainPath));

        ToolchainGrantRow afterRevoke = (await FindToolchainAsync())!;
        Assert.Equal(GrantState.Revoked, afterRevoke.State);
        Assert.Equal(first.FirstSeq, afterRevoke.GrantedSeq);
        Assert.Equal(revoked.FirstSeq, afterRevoke.RevokedSeq);

        AppendReceipt again = await AppendAsync(Other, granted with { PreGrantSddl = "D:(A;;FA;;;SY)" });

        ToolchainGrantRow regranted = (await FindToolchainAsync())!;
        Assert.Equal(new ToolchainGrantRow(WorkspaceEvents.ToolchainPath, Other, WorkspaceEvents.ToolchainSid, "D:(A;;FA;;;SY)", GrantState.Active, again.FirstSeq, RevokedSeq: null), regranted);
        Assert.Equal(new ToolchainGrant(Other, WorkspaceEvents.ToolchainPath, WorkspaceEvents.ToolchainSid, "D:(A;;FA;;;SY)"), regranted.ToGrant());
    }

    [Fact]
    public async Task A_toolchain_grant_needs_a_well_formed_payload_but_no_granted_workspace()
    {
        var granted = new ToolchainGranted(WorkspaceEvents.ToolchainPath, WorkspaceEvents.ToolchainSid, WorkspaceEvents.Sddl);

        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, granted with { Path = string.Empty });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, granted with { PreGrantSddl = string.Empty });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, granted with { CapabilitySid = "S-1-1-0" });
        Assert.Null(await FindToolchainAsync());

        // The product's own tool directory is granted before any workspace exists.
        await AppendAsync(Workspace, granted);

        Assert.Equal(Workspace, (await FindToolchainAsync())!.WorkspaceId);
        Assert.Null(await FindAsync(Workspace));
    }

    [Fact]
    public async Task A_launch_is_recorded_only_while_the_workspace_grant_is_in_force()
    {
        await RejectedAsync(ErrorCodes.EntityNotFound, Workspace, WorkspaceEvents.Launched());
        await RejectedAsync(ErrorCodes.EntityNotFound, Workspace, new ContainmentExited(4321, 0, TimedOut: false, 0, 1));
        await AppendAsync(Workspace, WorkspaceEvents.Granted(Workspace));

        await AppendAsync(Workspace, WorkspaceEvents.Launched());
        await AppendAsync(Workspace, new WorkspaceRevoked());

        await RejectedAsync(ErrorCodes.PreconditionViolated, Workspace, WorkspaceEvents.Launched());

        // The process that was running when the grant was revoked still reports how it ended.
        await AppendAsync(Workspace, new ContainmentExited(4321, 1, TimedOut: true, 1 << 20, 3));
    }

    [Fact]
    public async Task A_malformed_launch_or_exit_record_is_refused()
    {
        ContainmentLaunched good = WorkspaceEvents.Launched();
        await AppendAsync(Workspace, WorkspaceEvents.Granted(Workspace));

        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, good with { Pid = 0 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, good with { Tier = ContainmentTier.None });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, good with { ExecutablePath = string.Empty });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, good with { Network = string.Empty });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, good with { Network = new string('n', 65) });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, good with { CapabilitySids = [WorkspaceEvents.ToolchainSid, WorkspaceEvents.ReadSid] });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, good with { CapabilitySids = [WorkspaceEvents.ReadSid, WorkspaceEvents.ReadSid] });

        // Revision 13 (S-P2-25): a launch appended now carries the executable's volume serial, file id and size.
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, WorkspaceEvents.LaunchedBeforeRevision13());
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, good with { ExecutableFileId = null });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, good with { ExecutableSize = null });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, good with { ExecutableVolumeSerial = "00000000C0DEC0DE" });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, good with { ExecutableVolumeSerial = "c0dec0de" });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, good with { ExecutableFileId = "e5e00" });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, good with { ExecutableSize = -1 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, new ContainmentExited(0, 0, TimedOut: false, 0, 0));
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, new ContainmentExited(1, 0, TimedOut: false, -1, 0));
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace, new ContainmentExited(1, 0, TimedOut: false, 0, -1));

        // A host-control launch has no capabilities at all.
        await AppendAsync(Workspace, good with { Tier = ContainmentTier.HostControl, CapabilitySids = [] });
    }

    [Fact]
    public async Task Workspace_and_session_events_stay_on_their_own_streams()
    {
        await AppendAsync(Workspace, WorkspaceEvents.Granted(Workspace));

        await RejectedAsync(ErrorCodes.BatchInvalid, new WorkspaceRevoked());
        await RejectedAsync(ErrorCodes.BatchInvalid, Workspace, new SessionClosed());
        await RejectedAsync(ErrorCodes.BatchInvalid, Workspace, new EpochClosed(1));
    }

    [Fact]
    public async Task Grants_outlive_the_writer_and_recovery_leaves_them_alone()
    {
        await AppendAsync(Workspace, WorkspaceEvents.Granted(Workspace));
        await AppendAsync(Other, WorkspaceEvents.Granted(Other));
        await AppendAsync(Other, new WorkspaceRevoked());
        await AppendAsync(Workspace, new ToolchainGranted(WorkspaceEvents.ToolchainPath, WorkspaceEvents.ToolchainSid, WorkspaceEvents.Sddl));

        await ReopenAsync();

        await using JournalReader reader = Journal.OpenReader();
        WorkspaceGrantRow active = Assert.Single(await reader.ListActiveWorkspaceGrantsAsync(Ct));
        Assert.Equal(Workspace, active.WorkspaceId);
        Assert.Equal(GrantState.Revoked, (await reader.FindWorkspaceGrantAsync(Other, Ct))!.State);
        Assert.Equal(WorkspaceEvents.ToolchainPath, Assert.Single(await reader.ListActiveToolchainGrantsAsync(Ct)).Path);
        JournalStatistics statistics = await reader.GetStatisticsAsync(Ct);
        Assert.Equal(2, statistics.WorkspaceGrants);
        Assert.Equal(1, statistics.ToolchainGrants);
        Assert.Equal(new StreamVersion(2), await reader.GetStreamVersionAsync(StreamId.ForWorkspace(Workspace), Ct));
        await AppendAsync(Workspace, WorkspaceEvents.Launched());
        JournalAssert.Valid(Journal);
    }

    private Task<AppendReceipt> AppendAsync(WorkspaceId workspace, params EventPayload[] payloads) =>
        WorkspaceEvents.AppendAsync(Journal, Writer, workspace, payloads);

    private Task<Ag1Exception> RejectedAsync(ErrorCode code, WorkspaceId workspace, params EventPayload[] payloads) =>
        JournalAssert.RejectedAsync(Journal, code, () => AppendAsync(workspace, payloads));

    private async Task<WorkspaceGrantRow?> FindAsync(WorkspaceId workspace)
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.FindWorkspaceGrantAsync(workspace, Ct);
    }

    private async Task<ToolchainGrantRow?> FindToolchainAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.FindToolchainGrantAsync(WorkspaceEvents.ToolchainPath, Ct);
    }
}
