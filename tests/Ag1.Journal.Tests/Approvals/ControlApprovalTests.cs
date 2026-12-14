using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Approvals;

/// <summary>
/// Host-control approvals in the journal (design spec P3.5 batch 3, S-P3-28, SI-11; plan revisions 23 to 25):
/// asked about on the stream the action changes, usable once, before their expiry, in their own epoch, only on
/// that stream, only under the policy they were asked under, and consumed in the batch that applies the change.
/// </summary>
public sealed class ControlApprovalTests : OpenJournalTest
{
    private static readonly Sha256Digest Change = Sha256Digest.Compute("the change as shown"u8);

    [Fact]
    public async Task A_policy_change_is_asked_granted_and_consumed_in_the_batch_that_applies_it()
    {
        ApprovalId approval = await AskPolicyAsync();

        ApprovalRow asked = await ApprovalAsync(approval);
        Assert.Equal(ApprovalSubjects.PolicySet, asked.Subject);
        Assert.Equal(StreamId.Policy, asked.Stream);
        Assert.Null(asked.OperationId);
        Assert.Equal(PolicyDocument.Default.Revision, asked.PolicyRevision);
        Assert.Equal(Journal.Clock.GetUtcNow().AddSeconds(600), asked.RequestExpiresUtc);

        await PolicyStream.AppendAsync(Journal, Writer, new ApprovalGranted(approval));
        Assert.Equal(Journal.Clock.GetUtcNow().AddSeconds(30), (await ApprovalAsync(approval)).GrantExpiresUtc);

        await PolicyStream.AppendAsync(
            Journal,
            Writer,
            new ApprovalControlConsumed(approval, Change),
            PolicyStream.Mode(PolicyDocument.Default, SessionMode.Autonomous),
            PolicyStream.Add(PolicyDocument.Default.WithMode(SessionMode.Autonomous), PolicyStream.Docs));

        Assert.Equal(ApprovalState.Consumed, (await ApprovalAsync(approval)).State);
        await using (JournalReader reader = Journal.OpenReader())
        {
            Assert.Equal(SessionMode.Autonomous, (await reader.GetPolicyAsync(Ct)).Mode);
        }

        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_consumption_is_refused_without_the_change_it_pays_for_or_after_it()
    {
        ApprovalId approval = await AskPolicyAsync();
        await PolicyStream.AppendAsync(Journal, Writer, new ApprovalGranted(approval));

        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.PreconditionViolated,
            () => PolicyStream.AppendAsync(Journal, Writer, new ApprovalControlConsumed(approval, Change)));

        // The change first would make the approval's policy an older one: it is not current when it is spent.
        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.ApprovalStale,
            () => PolicyStream.AppendAsync(
                Journal,
                Writer,
                PolicyStream.Mode(PolicyDocument.Default, SessionMode.Autonomous),
                new ApprovalControlConsumed(approval, Change)));
        Assert.Equal(ApprovalState.Granted, (await ApprovalAsync(approval)).State);
    }

    [Fact]
    public async Task A_host_control_approval_is_used_once_for_the_action_it_was_shown()
    {
        ApprovalId approval = await AskPolicyAsync();
        await PolicyStream.AppendAsync(Journal, Writer, new ApprovalGranted(approval));

        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.ApprovalDigestMismatch,
            () => PolicyStream.AppendAsync(
                Journal,
                Writer,
                new ApprovalControlConsumed(approval, Sha256Digest.Compute("another change"u8)),
                PolicyStream.Mode(PolicyDocument.Default, SessionMode.Autonomous)));

        await PolicyStream.AppendAsync(
            Journal,
            Writer,
            new ApprovalControlConsumed(approval, Change),
            PolicyStream.Mode(PolicyDocument.Default, SessionMode.Autonomous));
        PolicyDocument now = PolicyDocument.Default.WithMode(SessionMode.Autonomous);
        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.ApprovalAlreadyConsumed,
            () => PolicyStream.AppendAsync(Journal, Writer, new ApprovalControlConsumed(approval, Change), PolicyStream.Mode(now, SessionMode.ReadOnly)));
    }

    [Fact]
    public async Task A_host_control_approval_expires_like_every_approval()
    {
        ApprovalId late = await AskPolicyAsync();
        Journal.Clock.Advance(TimeSpan.FromSeconds(600));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.ApprovalExpired, () => PolicyStream.AppendAsync(Journal, Writer, new ApprovalGranted(late)));

        ApprovalId slow = await AskPolicyAsync();
        await PolicyStream.AppendAsync(Journal, Writer, new ApprovalGranted(slow));
        Journal.Clock.Advance(TimeSpan.FromSeconds(30));
        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.ApprovalExpired,
            () => PolicyStream.AppendAsync(Journal, Writer, new ApprovalControlConsumed(slow, Change), PolicyStream.Mode(PolicyDocument.Default, SessionMode.Autonomous)));
    }

    [Fact]
    public async Task A_policy_change_voids_a_host_control_approval_asked_under_the_policy_before_it()
    {
        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.ApprovalStale,
            () => PolicyStream.AppendAsync(
                Journal,
                Writer,
                new ApprovalControlRequested(ApprovalId.New(Journal.Ids), ApprovalSubjects.PolicySet, Change, PolicyDocument.Default.WithMode(SessionMode.ReadOnly).Revision)));

        ApprovalId waiting = await AskPolicyAsync();
        ApprovalId other = await AskPolicyAsync();
        await PolicyStream.AppendAsync(Journal, Writer, new ApprovalGranted(other));
        await PolicyStream.AppendAsync(Journal, Writer, new ApprovalControlConsumed(other, Change), PolicyStream.Mode(PolicyDocument.Default, SessionMode.Autonomous));

        await JournalAssert.RejectedAsync(Journal, ErrorCodes.ApprovalStale, () => PolicyStream.AppendAsync(Journal, Writer, new ApprovalGranted(waiting)));
    }

    [Fact]
    public async Task A_host_control_approval_stands_only_on_the_stream_its_action_changes()
    {
        var workspace = new WorkspaceId(0x51);
        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.PreconditionViolated,
            () => WorkspaceEvents.AppendAsync(Journal, Writer, workspace, Requested(ApprovalSubjects.PolicySet)));
        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.PreconditionViolated,
            () => PolicyStream.AppendAsync(Journal, Writer, Requested(ApprovalSubjects.WorkspaceGrant)));
        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.PayloadInvalid,
            () => PolicyStream.AppendAsync(Journal, Writer, Requested(ApprovalSubjects.Operation)));

        ApprovalId approval = await AskPolicyAsync();
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ApprovalGranted(approval));
        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.PreconditionViolated,
            () => WorkspaceEvents.AppendAsync(Journal, Writer, workspace, new ApprovalGranted(approval)));

        // One workspace's approval is answered on that workspace's stream only, not on another's.
        ApprovalId grant = await AskWorkspaceAsync(workspace, ApprovalSubjects.WorkspaceGrant);
        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.PreconditionViolated,
            () => WorkspaceEvents.AppendAsync(Journal, Writer, new WorkspaceId(0x5a), new ApprovalGranted(grant)));

        // An operation's approval is not one a policy or workspace stream may answer.
        OperationId operation = await Session.ProposeAsync();
        ApprovalId operationApproval = await Session.AskAsync(operation);
        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.PreconditionViolated,
            () => PolicyStream.AppendAsync(Journal, Writer, new ApprovalGranted(operationApproval)));
    }

    [Fact]
    public async Task A_grant_is_asked_before_its_workspace_exists_and_consumed_with_its_grant()
    {
        var workspace = new WorkspaceId(0x52);
        ApprovalId approval = await AskWorkspaceAsync(workspace, ApprovalSubjects.WorkspaceGrant);
        await WorkspaceEvents.AppendAsync(Journal, Writer, workspace, new ApprovalGranted(approval));

        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.PreconditionViolated,
            () => WorkspaceEvents.AppendAsync(Journal, Writer, workspace, new ApprovalControlConsumed(approval, Change)));
        await WorkspaceEvents.AppendAsync(Journal, Writer, workspace, new ApprovalControlConsumed(approval, Change), WorkspaceEvents.Granted(workspace));

        Assert.Equal(ApprovalState.Consumed, (await ApprovalAsync(approval)).State);
        Assert.Equal(StreamId.ForWorkspace(workspace), (await ApprovalAsync(approval)).Stream);
        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.PreconditionViolated,
            () => WorkspaceEvents.AppendAsync(Journal, Writer, workspace, Requested(ApprovalSubjects.WorkspaceGrant)));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_revoke_is_asked_about_a_granted_workspace_and_consumed_alone_before_the_revoke()
    {
        var workspace = new WorkspaceId(0x53);
        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.PreconditionViolated,
            () => WorkspaceEvents.AppendAsync(Journal, Writer, workspace, Requested(ApprovalSubjects.WorkspaceRevoke)));
        await WorkspaceEvents.AppendAsync(Journal, Writer, workspace, WorkspaceEvents.Granted(workspace));

        ApprovalId approval = await AskWorkspaceAsync(workspace, ApprovalSubjects.WorkspaceRevoke);
        await WorkspaceEvents.AppendAsync(Journal, Writer, workspace, new ApprovalGranted(approval));
        await WorkspaceEvents.AppendAsync(Journal, Writer, workspace, new ApprovalControlConsumed(approval, Change));
        await WorkspaceEvents.AppendAsync(Journal, Writer, workspace, new WorkspaceRevoked());

        Assert.Equal(ApprovalState.Consumed, (await ApprovalAsync(approval)).State);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Recovery_voids_a_waiting_host_control_approval_on_its_own_stream()
    {
        var workspace = new WorkspaceId(0x54);
        ApprovalId waiting = await AskPolicyAsync();
        ApprovalId granted = await AskWorkspaceAsync(workspace, ApprovalSubjects.WorkspaceGrant);
        await WorkspaceEvents.AppendAsync(Journal, Writer, workspace, new ApprovalGranted(granted));

        await ReopenAsync();

        Assert.Equal(ApprovalState.Voided, (await ApprovalAsync(waiting)).State);
        Assert.Equal(ApprovalState.Voided, (await ApprovalAsync(granted)).State);
        await using (JournalReader reader = Journal.OpenReader())
        {
            Assert.Equal(new StreamVersion(3), await reader.GetStreamVersionAsync(StreamId.ForWorkspace(workspace), Ct));
            Assert.Equal(new StreamVersion(2), await reader.GetStreamVersionAsync(StreamId.Policy, Ct));
        }

        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.ApprovalFenced,
            () => WorkspaceEvents.AppendAsync(Journal, Writer, workspace, new ApprovalControlConsumed(granted, Change), WorkspaceEvents.Granted(workspace)));
        JournalAssert.Valid(Journal);
    }

    private ApprovalControlRequested Requested(string subject) =>
        new(ApprovalId.New(Journal.Ids), subject, Change, PolicyDocument.Default.Revision);

    private async Task<ApprovalId> AskPolicyAsync()
    {
        PolicyRevision current;
        await using (JournalReader reader = Journal.OpenReader())
        {
            current = (await reader.GetPolicyAsync(Ct)).Revision;
        }

        ApprovalId approval = ApprovalId.New(Journal.Ids);
        await PolicyStream.AppendAsync(Journal, Writer, new ApprovalControlRequested(approval, ApprovalSubjects.PolicySet, Change, current));
        return approval;
    }

    private async Task<ApprovalId> AskWorkspaceAsync(WorkspaceId workspace, string subject)
    {
        ApprovalId approval = ApprovalId.New(Journal.Ids);
        await WorkspaceEvents.AppendAsync(Journal, Writer, workspace, new ApprovalControlRequested(approval, subject, Change, PolicyDocument.Default.Revision));
        return approval;
    }
}
