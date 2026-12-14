using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Approvals;

/// <summary>
/// A session's own mode (design spec P3.5 batch 3, B-P3-07; plan revision 26): kept in its row; one looser than
/// the policy's in force only with the consumed <c>session.mode</c> approval of exactly that session, workspace
/// and mode, asked on the workspace's stream under the policy in force; a stricter one with none.
/// </summary>
public sealed class SessionModeTests : OpenJournalTest
{
    private readonly WorkspaceId _workspace = new(0x61);

    [Fact]
    public async Task A_stricter_mode_needs_no_approval_and_is_kept_in_the_sessions_row()
    {
        SessionId session = SessionId.New(Journal.Ids);

        await CreateAsync(session, SessionMode.ReadOnly, approval: null);

        Assert.Equal(SessionMode.ReadOnly, (await RowAsync(session)).Mode);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_looser_mode_without_an_approval_is_refused()
    {
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.ActionDenied, () => CreateAsync(SessionId.New(Journal.Ids), SessionMode.Autonomous, approval: null));
    }

    [Fact]
    public async Task A_looser_mode_with_the_consumed_approval_of_exactly_this_session_is_kept()
    {
        await WorkspaceEvents.AppendAsync(Journal, Writer, _workspace, WorkspaceEvents.Granted(_workspace));
        SessionId session = SessionId.New(Journal.Ids);
        ApprovalId approval = await ApproveAsync(ControlDigests.ModeForSession(session, _workspace, SessionMode.Autonomous, PolicyDocument.Default.Revision), consume: true);

        await CreateAsync(session, SessionMode.Autonomous, approval);

        Assert.Equal(SessionMode.Autonomous, (await RowAsync(session)).Mode);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task An_approval_for_another_session_or_another_mode_or_not_yet_spent_allows_nothing()
    {
        await WorkspaceEvents.AppendAsync(Journal, Writer, _workspace, WorkspaceEvents.Granted(_workspace));
        SessionId session = SessionId.New(Journal.Ids);
        PolicyRevision policy = PolicyDocument.Default.Revision;
        ApprovalId forAnother = await ApproveAsync(ControlDigests.ModeForSession(SessionId.New(Journal.Ids), _workspace, SessionMode.Autonomous, policy), consume: true);
        ApprovalId notSpent = await ApproveAsync(ControlDigests.ModeForSession(session, _workspace, SessionMode.Autonomous, policy), consume: false);

        await JournalAssert.RejectedAsync(Journal, ErrorCodes.ActionDenied, () => CreateAsync(session, SessionMode.Autonomous, forAnother));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.ActionDenied, () => CreateAsync(session, SessionMode.Autonomous, notSpent));
    }

    [Fact]
    public async Task A_session_mode_approval_spent_before_a_policy_change_allows_nothing_after_it()
    {
        await WorkspaceEvents.AppendAsync(Journal, Writer, _workspace, WorkspaceEvents.Granted(_workspace));
        SessionId session = SessionId.New(Journal.Ids);
        ApprovalId approval = await ApproveAsync(ControlDigests.ModeForSession(session, _workspace, SessionMode.Autonomous, PolicyDocument.Default.Revision), consume: true);
        await PolicyStream.AppendAsync(Journal, Writer, PolicyStream.Add(PolicyDocument.Default, PolicyStream.Docs));

        await JournalAssert.RejectedAsync(Journal, ErrorCodes.ActionDenied, () => CreateAsync(session, SessionMode.Autonomous, approval));
    }

    private async Task<ApprovalId> ApproveAsync(Sha256Digest digest, bool consume)
    {
        ApprovalId approval = ApprovalId.New(Journal.Ids);
        await WorkspaceEvents.AppendAsync(Journal, Writer, _workspace, new ApprovalControlRequested(approval, ApprovalSubjects.SessionMode, digest, PolicyDocument.Default.Revision));
        await WorkspaceEvents.AppendAsync(Journal, Writer, _workspace, new ApprovalGranted(approval));
        if (consume)
        {
            await WorkspaceEvents.AppendAsync(Journal, Writer, _workspace, new ApprovalControlConsumed(approval, digest));
        }

        return approval;
    }

    private async Task CreateAsync(SessionId session, SessionMode mode, ApprovalId? approval)
    {
        PolicyRevision current;
        await using (JournalReader reader = Journal.OpenReader())
        {
            current = (await reader.GetPolicyAsync(Ct)).Revision;
        }

        NewEvent created = EventRegistry.CreateEvent(EventId.New(Journal.Ids), new SessionCreated(_workspace, current, mode, approval));
        await Writer.AppendAsync(new AppendBatch(StreamId.ForSession(session), StreamVersion.Empty, [created]), Ct);
    }

    private async Task<SessionRow> RowAsync(SessionId session)
    {
        await using JournalReader reader = Journal.OpenReader();
        return (await reader.FindSessionAsync(session, Ct))!;
    }
}
