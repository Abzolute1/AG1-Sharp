using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The owner decisions of journal schema 6 (design spec P4.4 contracts 1, 11 and 18; plan revision 35, D9): a
/// stalled goal resumes, a goal under review is accepted or returned, unresolved reservations are reviewed and an
/// operation is undone only with a host-control approval asked on the session's own stream and consumed earlier in the
/// batch, whose digest is the one the journal recomputes from exactly that decision.
/// </summary>
public sealed class DecisionProjectionTests : GoalJournalTest
{
    private static readonly Sha256Digest Args = Sha256Digest.Compute("args"u8);
    private static readonly Sha256Digest Result = Sha256Digest.Compute("result"u8);
    private static readonly Sha256Digest Target = Sha256Digest.Compute("target"u8);
    private static readonly Sha256Digest Before = Sha256Digest.Compute("before image"u8);
    private static readonly Sha256Digest After = Sha256Digest.Compute("after image"u8);

    [Fact]
    public async Task A_stalled_goal_resumes_only_with_the_owners_approval_of_exactly_that_stall()
    {
        GoalId goal = await StalledByRepetitionAsync();
        Sha256Digest right = OwnerDecisionDigest.Resume(goal, nameof(StallReason.Repetition));
        ApprovalId wrong = await GrantedAsync(ApprovalSubjects.GoalResume, OwnerDecisionDigest.Resume(goal, nameof(StallReason.NoProgress)));
        ApprovalId approval = await GrantedAsync(ApprovalSubjects.GoalResume, right);
        ApprovalId otherSubject = await GrantedAsync(ApprovalSubjects.Undo, right);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalResumed(goal));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(otherSubject, right), new GoalResumed(goal));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(wrong, OwnerDecisionDigest.Resume(goal, nameof(StallReason.NoProgress))), new GoalResumed(goal));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(approval, right));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalResumed(goal), Consumed(approval, right));
        await Session.AppendAsync(Consumed(approval, right), new GoalResumed(goal));

        GoalRow resumed = await GoalAsync(goal);
        Assert.Equal((GoalPhase.Executing, null, 0, 0), (resumed.Phase, resumed.StallReason, resumed.GuardBlocks, resumed.StallCount));
        Assert.Equal(ApprovalState.Consumed, (await ApprovalAsync(approval)).State);
        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalResumed(goal));

        // The signals start again: one more block does not stall the goal at once.
        await Session.AppendAsync(new GuardBlocked("read", Args, Target));
        Assert.Equal(1, (await GoalAsync(goal)).GuardBlocks);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_goal_stalled_on_unresolved_usage_resumes_once_the_owner_has_reviewed_every_reservation()
    {
        GoalId goal = await StartGoalAsync();
        OperationId operation = await Session.ProposeAsync();
        BudgetReserved[] calls = [Tool(goal, operation), Tool(goal, operation), Tool(goal, operation), Tool(goal, operation), Tool(goal, operation)];
        await Session.AppendAsync(calls);
        await Session.AppendAsync(new BudgetSettled(calls[4].ReservationId, 0));
        await Session.AppendAsync([.. calls.Take(4).Select(static call => (EventPayload)new BudgetUnresolved(call.ReservationId)), new GoalStalled(goal, StallReason.UsageUnresolved)]);
        ReservationId[] first = [calls[0].ReservationId, calls[1].ReservationId, calls[2].ReservationId];
        Sha256Digest three = OwnerDecisionDigest.Resolve(goal, first);
        ApprovalId review = await GrantedAsync(ApprovalSubjects.BudgetResolve, three);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new BudgetReviewed(first));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(review, three), new BudgetReviewed([.. first, calls[3].ReservationId]));
        await RejectedAsync(ErrorCodes.PayloadInvalid, Consumed(review, three), new BudgetReviewed([]));
        await RejectedAsync(ErrorCodes.PayloadInvalid, Consumed(review, three), new BudgetReviewed([calls[0].ReservationId, calls[0].ReservationId]));
        await RejectedAsync(ErrorCodes.EntityNotFound, Consumed(review, three), new BudgetReviewed([ReservationId.New(Journal.Ids)]));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(review, three), new BudgetReviewed([calls[4].ReservationId]));
        await Session.AppendAsync(Consumed(review, three), new BudgetReviewed([first[2], first[0], first[1]]));

        Sha256Digest resume = OwnerDecisionDigest.Resume(goal, nameof(StallReason.UsageUnresolved));
        ApprovalId early = await GrantedAsync(ApprovalSubjects.GoalResume, resume);
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(early, resume), new GoalResumed(goal));
        Sha256Digest last = OwnerDecisionDigest.Resolve(goal, [calls[3].ReservationId]);
        ApprovalId rest = await GrantedAsync(ApprovalSubjects.BudgetResolve, last);
        await Session.AppendAsync(Consumed(rest, last), new BudgetReviewed([calls[3].ReservationId]), Consumed(early, resume), new GoalResumed(goal));

        // Nothing is refunded: the reviewed reservations stay charged in full.
        await using (JournalReader reader = Journal.OpenReader())
        {
            Assert.Equal(
                [BudgetState.Reviewed, BudgetState.Reviewed, BudgetState.Reviewed, BudgetState.Reviewed, BudgetState.Settled],
                (await reader.ListBudgetAsync(goal, Ct)).Select(static row => row.State));
        }

        Assert.Equal(GoalPhase.Executing, (await GoalAsync(goal)).Phase);
        ApprovalId again = await GrantedAsync(ApprovalSubjects.BudgetResolve, last);
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(again, last), new BudgetReviewed([calls[3].ReservationId]));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_goal_paused_at_a_limit_resumes_only_under_new_limits_its_approval_names_and_keeps_what_it_spent()
    {
        // Row D-P8-115: a limit reached pauses the goal; without new limits, or under limits still reached, it does not resume.
        GoalStarted started = await StartedAsync() with { Budgets = new GoalBudgets(1_000, 14_400_000, 2, 300) };
        await Session.AppendAsync(started);
        GoalId goal = started.GoalId;
        OperationId operation = await Session.ProposeAsync();
        BudgetReserved last = Tool(goal, operation, BudgetClass.Verification);
        await Session.AppendAsync(Tool(goal, operation), last);
        await Session.AppendAsync(new BudgetSettled(last.ReservationId, 0), new GoalStalled(goal, StallReason.BudgetExhausted));
        Sha256Digest bare = OwnerDecisionDigest.Resume(goal, nameof(StallReason.BudgetExhausted));
        GoalBudgets same = started.Budgets;
        GoalBudgets more = started.Budgets with { ToolCalls = 4 };
        Sha256Digest underSame = OwnerDecisionDigest.Resume(goal, nameof(StallReason.BudgetExhausted), (same.Tokens, same.WallClockMs, same.ToolCalls, same.ModelRequests));
        Sha256Digest underMore = OwnerDecisionDigest.Resume(goal, nameof(StallReason.BudgetExhausted), (more.Tokens, more.WallClockMs, more.ToolCalls, more.ModelRequests));
        ApprovalId plain = await GrantedAsync(ApprovalSubjects.GoalResume, bare);
        ApprovalId still = await GrantedAsync(ApprovalSubjects.GoalResume, underSame);
        ApprovalId approval = await GrantedAsync(ApprovalSubjects.GoalResume, underMore);

        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(plain, bare), new GoalResumed(goal));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(still, underSame), new GoalResumed(goal, same));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(plain, bare), new GoalResumed(goal, more));
        await RejectedAsync(ErrorCodes.PayloadInvalid, Consumed(approval, underMore), new GoalResumed(goal, more with { ModelRequests = 0 }));
        await Session.AppendAsync(Consumed(approval, underMore), new GoalResumed(goal, more));

        GoalRow resumed = await GoalAsync(goal);
        Assert.Equal((GoalPhase.Executing, (StallReason?)null, more), (resumed.Phase, resumed.StallReason, resumed.Budgets));
        await using (JournalReader reader = Journal.OpenReader())
        {
            Assert.Equal(2, (await reader.ListBudgetAsync(goal, Ct)).Count);
        }

        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task The_owners_pause_holds_a_working_goal_where_it_is_until_a_resume_bound_to_the_pause()
    {
        GoalId goal = await StartGoalAsync();
        await Session.AppendAsync(new GoalPaused(goal));

        GoalRow paused = await GoalAsync(goal);
        Assert.Equal((GoalPhase.Stalled, (StallReason?)null), (paused.Phase, paused.StallReason));
        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalPaused(goal));
        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalStalled(goal, StallReason.NoProgress));

        Sha256Digest wrong = OwnerDecisionDigest.Resume(goal, nameof(StallReason.Repetition));
        Sha256Digest right = OwnerDecisionDigest.Resume(goal, "Paused");
        ApprovalId denied = await GrantedAsync(ApprovalSubjects.GoalResume, wrong);
        ApprovalId approval = await GrantedAsync(ApprovalSubjects.GoalResume, right);
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(denied, wrong), new GoalResumed(goal));
        await Session.AppendAsync(Consumed(approval, right), new GoalResumed(goal));

        Assert.Equal(GoalPhase.Executing, (await GoalAsync(goal)).Phase);
        JournalAssert.Valid(Journal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_goal_under_review_is_answered_only_with_approval_bound_to_that_review_and_answer(bool accept)
    {
        GoalId goal = await StartGoalAsync(verifiers: []);
        await CommittingAsync(goal);
        var review = new GoalReviewRequired(goal, [ReviewReason.NoVerifier], [], Revision, []);
        await Session.AppendAsync(review);
        Sha256Digest shown = Sha256Digest.Compute(EventRegistry.Encode(review));
        Sha256Digest right = OwnerDecisionDigest.Review(goal, accept, shown);
        Sha256Digest otherAnswer = OwnerDecisionDigest.Review(goal, !accept, shown);
        Sha256Digest otherReview = OwnerDecisionDigest.Review(goal, accept, Sha256Digest.Compute("another review"u8));
        ApprovalId flipped = await GrantedAsync(ApprovalSubjects.GoalReview, otherAnswer);
        ApprovalId stale = await GrantedAsync(ApprovalSubjects.GoalReview, otherReview);
        ApprovalId approval = await GrantedAsync(ApprovalSubjects.GoalReview, right);
        EventPayload answer = accept ? new GoalReviewAccepted(goal) : new GoalReviewReturned(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, answer);
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(flipped, otherAnswer), answer);
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(stale, otherReview), answer);
        await Session.AppendAsync(Consumed(approval, right), answer);

        GoalRow answered = await GoalAsync(goal);
        Assert.Equal(accept ? GoalPhase.Completed : GoalPhase.Executing, answered.Phase);
        Assert.Equal(accept, answered.OutcomeSeq is not null);
        await using (JournalReader reader = Journal.OpenReader())
        {
            Assert.Equal(accept ? null : goal, (await reader.FindActiveGoalAsync(Session.SessionId, Ct))?.GoalId);
        }

        await RejectedAsync(ErrorCodes.IllegalTransition, Consumed(flipped, otherAnswer), new GoalReviewReturned(goal));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_succeeded_write_is_undone_once_with_the_owners_approval_of_its_after_image()
    {
        OperationId write = await Session.StartNewOperationAsync("write");
        await Session.SucceedAsync(write);
        Sha256Digest right = OwnerDecisionDigest.Undo(write, After);
        ApprovalId wrong = await GrantedAsync(ApprovalSubjects.Undo, OwnerDecisionDigest.Undo(write, Before));
        ApprovalId approval = await GrantedAsync(ApprovalSubjects.Undo, right);
        await Session.AppendAsync(new GuardObserved("read", Args, Result, Target), new GuardObserved("read", Args, Result, Target));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new UndoCompleted(write, Before, After));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(wrong, OwnerDecisionDigest.Undo(write, Before)), new UndoCompleted(write, Before, After));
        await RejectedAsync(ErrorCodes.PayloadInvalid, Consumed(approval, right), new UndoCompleted(write, After, After));
        await Session.AppendAsync(Consumed(approval, right), new UndoCompleted(write, Before, After), new GuardCleared(Target));

        await using (JournalReader reader = Journal.OpenReader())
        {
            Assert.All(await reader.ListGuardAsync(Session.SessionId, Ct), static row => Assert.NotNull(row.ClearedSeq));
        }

        ApprovalId again = await GrantedAsync(ApprovalSubjects.Undo, right);
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(again, right), new UndoNotApplied(write, "AG1-UND-001"));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Only_a_succeeded_write_or_edit_is_undone_and_an_undo_not_applied_says_why()
    {
        OperationId read = await Session.StartNewOperationAsync("read");
        await Session.SucceedAsync(read);
        OperationId running = await Session.StartNewOperationAsync("edit");
        OperationId edit = await Session.StartNewOperationAsync("edit");
        await Session.SucceedAsync(edit);
        ApprovalId approval = await GrantedAsync(ApprovalSubjects.Undo, OwnerDecisionDigest.Undo(edit, After));
        ApprovalControlConsumed consumed = Consumed(approval, OwnerDecisionDigest.Undo(edit, After));

        await RejectedAsync(ErrorCodes.PreconditionViolated, consumed, new UndoNotApplied(read, "AG1-UND-001"));
        await RejectedAsync(ErrorCodes.PreconditionViolated, consumed, new UndoNotApplied(running, "AG1-UND-001"));
        await RejectedAsync(ErrorCodes.PayloadInvalid, consumed, new UndoNotApplied(edit, string.Empty));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new UndoNotApplied(edit, "AG1-UND-001"));

        // An undo that writes nothing is paid for by the undo approval of its operation, whatever after-image it showed.
        await Session.AppendAsync(consumed, new UndoNotApplied(edit, "AG1-UND-001"));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GuardCleared(Target));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_review_names_unresolved_reservations_of_one_goal_of_its_own_session()
    {
        GoalId first = await StartGoalAsync();
        OperationId early = await Session.ProposeAsync();
        BudgetReserved old = Tool(first, early);
        await Session.AppendAsync(old);
        await Session.AppendAsync(new BudgetUnresolved(old.ReservationId), new GoalAbandoned(first, "Replanned."));
        GoalId second = await StartGoalAsync();
        OperationId late = await Session.ProposeAsync();
        BudgetReserved recent = Tool(second, late);
        await Session.AppendAsync(recent);
        await Session.AppendAsync(new BudgetUnresolved(recent.ReservationId));
        Sha256Digest both = OwnerDecisionDigest.Resolve(first, [old.ReservationId, recent.ReservationId]);
        ApprovalId approval = await GrantedAsync(ApprovalSubjects.BudgetResolve, both);

        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(approval, both), new BudgetReviewed([old.ReservationId, recent.ReservationId]));

        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        Sha256Digest theirs = OwnerDecisionDigest.Resolve(second, [recent.ReservationId]);
        ApprovalId stranger = ApprovalId.New(Journal.Ids);
        await other.AppendAsync(new ApprovalControlRequested(stranger, ApprovalSubjects.BudgetResolve, theirs, PolicyDocument.Default.Revision), new ApprovalGranted(stranger));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityNotFound, () => other.AppendAsync(Consumed(stranger, theirs), new BudgetReviewed([recent.ReservationId])));
    }

    [Theory]
    [InlineData("resume")]
    [InlineData("review")]
    [InlineData("budget")]
    [InlineData("undo")]
    public async Task A_closed_session_takes_no_decision(string decision)
    {
        (string subject, Sha256Digest digest, EventPayload change) = decision switch
        {
            "resume" => await ResumableAsync(),
            "review" => await UnderReviewAsync(),
            "budget" => await UnresolvedAsync(),
            _ => await UndoableAsync(),
        };
        ApprovalId approval = await GrantedAsync(subject, digest);
        await Session.AppendAsync(new SessionClosed());

        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(approval, digest), change);
    }

    [Fact]
    public async Task A_decisions_approval_is_denied_or_expires_on_its_own_stream()
    {
        ApprovalId denied = ApprovalId.New(Journal.Ids);
        ApprovalId expired = ApprovalId.New(Journal.Ids);
        await Session.AppendAsync(
            new ApprovalControlRequested(denied, ApprovalSubjects.Undo, After, PolicyDocument.Default.Revision),
            new ApprovalControlRequested(expired, ApprovalSubjects.GoalReview, After, PolicyDocument.Default.Revision));

        await Session.AppendAsync(new ApprovalDenied(denied), new ApprovalExpired(expired));

        Assert.Equal((ApprovalState.Denied, ApprovalState.Expired), ((await ApprovalAsync(denied)).State, (await ApprovalAsync(expired)).State));
        await RejectedAsync(ErrorCodes.IllegalTransition, new ApprovalGranted(denied));
    }

    [Fact]
    public async Task A_changed_verifier_is_pinned_only_by_the_goal_that_pays_for_its_activation()
    {
        Sha256Digest test = OwnerDecisionDigest.Activate(Test.VerifierId, Test.DefinitionDigest);
        Sha256Digest other = OwnerDecisionDigest.Activate("other.test", Test.DefinitionDigest);
        ApprovalId approval = await GrantedAsync(ApprovalSubjects.VerifierActivate, test);
        ApprovalId unpinned = await GrantedAsync(ApprovalSubjects.VerifierActivate, other);
        GoalStarted started = await StartedAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(approval, test));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Consumed(unpinned, other), started);
        await Session.AppendAsync(Consumed(approval, test), started);

        Assert.Equal(GoalPhase.Executing, (await GoalAsync(started.GoalId)).Phase);
    }

    [Fact]
    public async Task An_owner_decision_is_asked_on_its_own_sessions_stream()
    {
        ApprovalId approval = await GrantedAsync(ApprovalSubjects.Undo, After);
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);

        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PreconditionViolated, () => other.AppendAsync(Consumed(approval, After)));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ApprovalControlRequested(ApprovalId.New(Journal.Ids), ApprovalSubjects.PolicySet, After, PolicyDocument.Default.Revision));
        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.PreconditionViolated,
            () => WorkspaceEvents.AppendAsync(Journal, Writer, Session.WorkspaceId, new ApprovalControlRequested(ApprovalId.New(Journal.Ids), ApprovalSubjects.GoalResume, After, PolicyDocument.Default.Revision)));
        await Session.AppendAsync(new SessionClosed());
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ApprovalControlRequested(ApprovalId.New(Journal.Ids), ApprovalSubjects.Undo, After, PolicyDocument.Default.Revision));
    }

    [Fact]
    public async Task Recovery_voids_an_owner_decisions_approval_that_was_never_used()
    {
        ApprovalId requested = ApprovalId.New(Journal.Ids);
        await Session.AppendAsync(new ApprovalControlRequested(requested, ApprovalSubjects.GoalResume, After, PolicyDocument.Default.Revision));
        ApprovalId granted = await GrantedAsync(ApprovalSubjects.Undo, After);

        await ReopenAsync();

        Assert.Equal(ApprovalState.Voided, (await ApprovalAsync(requested)).State);
        Assert.Equal(ApprovalState.Voided, (await ApprovalAsync(granted)).State);
        JournalAssert.Valid(Journal);
    }

    private static ApprovalControlConsumed Consumed(ApprovalId approval, Sha256Digest digest) => new(approval, digest);

    private async Task<ApprovalId> GrantedAsync(string subject, Sha256Digest digest)
    {
        ApprovalId approval = ApprovalId.New(Journal.Ids);
        await Session.AppendAsync(new ApprovalControlRequested(approval, subject, digest, PolicyDocument.Default.Revision), new ApprovalGranted(approval));
        return approval;
    }

    private async Task<(string, Sha256Digest, EventPayload)> ResumableAsync()
    {
        GoalId goal = await StalledByRepetitionAsync();
        return (ApprovalSubjects.GoalResume, OwnerDecisionDigest.Resume(goal, nameof(StallReason.Repetition)), new GoalResumed(goal));
    }

    private async Task<(string, Sha256Digest, EventPayload)> UnderReviewAsync()
    {
        GoalId goal = await StartGoalAsync(verifiers: []);
        await CommittingAsync(goal);
        var review = new GoalReviewRequired(goal, [ReviewReason.NoVerifier], [], Revision, []);
        await Session.AppendAsync(review);
        return (ApprovalSubjects.GoalReview, OwnerDecisionDigest.Review(goal, accept: true, Sha256Digest.Compute(EventRegistry.Encode(review))), new GoalReviewAccepted(goal));
    }

    private async Task<(string, Sha256Digest, EventPayload)> UnresolvedAsync()
    {
        GoalId goal = await StartGoalAsync();
        OperationId operation = await Session.ProposeAsync();
        BudgetReserved call = Tool(goal, operation);
        await Session.AppendAsync(call);
        await Session.AppendAsync(new BudgetUnresolved(call.ReservationId));
        return (ApprovalSubjects.BudgetResolve, OwnerDecisionDigest.Resolve(goal, [call.ReservationId]), new BudgetReviewed([call.ReservationId]));
    }

    private async Task<(string, Sha256Digest, EventPayload)> UndoableAsync()
    {
        OperationId write = await Session.StartNewOperationAsync("write");
        await Session.SucceedAsync(write);
        return (ApprovalSubjects.Undo, OwnerDecisionDigest.Undo(write, After), new UndoCompleted(write, Before, After));
    }

    private async Task<GoalId> StalledByRepetitionAsync()
    {
        GoalId goal = await StartGoalAsync();
        await Session.AppendAsync(new GuardObserved("read", Args, Result, Target), new GuardObserved("read", Args, Result, Target));
        await Session.AppendAsync(new GuardBlocked("read", Args, Target));
        await Session.AppendAsync(new GuardBlocked("read", Args, Target), new GoalStalled(goal, StallReason.Repetition));
        return goal;
    }

    private BudgetReserved Tool(GoalId goal, OperationId operation, BudgetClass kind = BudgetClass.Normal) =>
        new(ReservationId.New(Journal.Ids), goal, kind, BudgetKind.ToolCall, 0, OperationId: operation);
}
