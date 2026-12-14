using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// The owner decisions of journal schema 6 (design spec P4.4 contracts 1, 11 and 18; plan revision 35,
/// design notes D1, D9, D10 and D12): resuming a stalled goal, accepting or returning a goal
/// under review, reviewing unresolved reservations, and undoing a write or an edit. Each is paid for by a
/// host-control approval consumed earlier in its batch whose action digest is the one
/// <see cref="OwnerDecisionDigest"/> computes from the decision, so an approval pays only for what the user was shown.
/// </summary>
internal static class DecisionRules
{
    /// <summary>The most reservations one review names.</summary>
    public const int MaxReviewed = 100;

    public static void Apply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        switch (payload)
        {
            case GoalResumed resumed:
                Resume(resumed, session, context, tables);
                break;
            case GoalReviewAccepted accepted:
                Answer(accepted.GoalId, accept: true, session, context, tables);
                break;
            case GoalReviewReturned returned:
                Answer(returned.GoalId, accept: false, session, context, tables);
                break;
            case BudgetReviewed reviewed:
                ReviewBudget(reviewed, session, context, tables);
                break;
            case UndoCompleted completed:
                Undo(completed.OperationId, completed.BeforeDigest != completed.AfterDigest, OwnerDecisionDigest.Undo(completed.OperationId, completed.AfterDigest), "Completed", session, context, tables);
                context.Batch.MutationSucceeded();
                break;
            case UndoNotApplied notApplied:
                if (notApplied.Reason.Length is 0 or > TaskStateRules.MaxText)
                {
                    throw Reject.InvalidPayload($"An undo that was not applied says why, in 1 to {TaskStateRules.MaxText} UTF-16 units.");
                }

                Undo(notApplied.OperationId, wellFormed: true, digest: null, "NotApplied", session, context, tables);
                break;
        }
    }

    /// <summary>
    /// A consumed approval of <paramref name="subject"/> must have paid for this decision earlier in its batch;
    /// <paramref name="digest"/> null accepts any approval of the subject (an undo that wrote nothing).
    /// </summary>
    public static void RequirePaid(string subject, Sha256Digest? digest, in EventContext context)
    {
        if (!context.Replaying && !context.Batch.TryDischargeDecision(subject, digest))
        {
            throw Reject.Precondition($"This decision is the user's: it needs a consumed '{subject}' approval for exactly it, earlier in its batch.");
        }
    }

    private static void Resume(GoalResumed resumed, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "A goal cannot resume while");
        GoalRow goal = GoalRules.Load(resumed.GoalId, session, tables);
        if (goal.Phase != GoalPhase.Stalled)
        {
            throw new JournalException(ErrorCodes.IllegalTransition, $"Illegal transition: goal {goal.GoalId} is {goal.Phase}; only a stalled or paused goal resumes.");
        }

        // A goal the owner paused is stalled with no reason (schema 13); new limits hold from here, its spend kept (row D-P8-115).
        StallReason? reason = goal.StallReason;
        if (resumed.Budgets is { } limits)
        {
            GoalRules.RequireLimits(limits);
            goal = goal with { Budgets = limits };
        }

        int unresolved = tables.Budget.CountUnresolved(goal.GoalId);
        if ((reason == StallReason.UsageUnresolved ? unresolved > 0 : unresolved > BudgetArithmetic.MaxUnresolved)
            || BudgetRules.Exhausted(goal, tables) || BudgetRules.OutOfTime(goal, context, tables))
        {
            throw Reject.Precondition($"Goal {goal.GoalId} cannot resume: it is at a limit of its budget, or carries unresolved reservations the user has not reviewed.");
        }

        RequirePaid(ApprovalSubjects.GoalResume, OwnerDecisionDigest.Resume(goal.GoalId, ResumeReason(reason), resumed.Budgets is { } set ? (set.Tokens, set.WallClockMs, set.ToolCalls, set.ModelRequests) : null), context);

        // A resumed goal starts its signals again: the same triple or one more block does not stall it at once.
        tables.Goals.Write(goal with { Phase = GoalPhase.Executing, StallReason = null, StallCount = 0, GuardBlocks = 0, LastSeq = context.Seq });
    }

    /// <summary>The reason a resume's digest names: the stall's, or <c>Paused</c> for a goal the owner paused (row D-P8-115).</summary>
    public static string ResumeReason(StallReason? reason) => reason?.ToString() ?? "Paused";

    private static void Answer(GoalId goalId, bool accept, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "A review cannot be answered while");
        GoalRow goal = GoalRules.Load(goalId, session, tables);
        if (goal.Phase != GoalPhase.ReviewRequired || goal.OutcomeSeq is not { } reviewSeq)
        {
            throw new JournalException(ErrorCodes.IllegalTransition, $"Illegal transition: goal {goal.GoalId} is {goal.Phase}; only a goal under review is accepted or returned.");
        }

        if (!context.Replaying)
        {
            StoredEvent review = tables.Events.Read(reviewSeq.Value, 1) is [{ Type: EventTypes.GoalReviewRequired } found] && found.Seq == reviewSeq.Value
                ? found
                : throw new JournalException(ErrorCodes.ProjectionMismatch, $"The review of goal {goal.GoalId} is not event {reviewSeq}.");
            RequirePaid(ApprovalSubjects.GoalReview, OwnerDecisionDigest.Review(goal.GoalId, accept, new Sha256Digest(review.PayloadSha256)), context);
        }

        GoalRow moved = GoalRules.Move(goal, GoalPhase.ReviewRequired, accept ? GoalPhase.Completed : GoalPhase.Executing, context, tables);
        if (!accept)
        {
            tables.Goals.Write(moved with { OutcomeSeq = null });
        }
    }

    private static void ReviewBudget(BudgetReviewed reviewed, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (session.State == SessionState.Closed)
        {
            throw Reject.Precondition($"Session {session.SessionId} is closed.");
        }

        if (reviewed.ReservationIds.Count is 0 or > MaxReviewed || reviewed.ReservationIds.Distinct().Count() != reviewed.ReservationIds.Count)
        {
            throw Reject.InvalidPayload($"A review names 1 to {MaxReviewed} reservations, each once.");
        }

        var entries = new List<BudgetEntryRow>();
        foreach (ReservationId id in reviewed.ReservationIds)
        {
            BudgetEntryRow entry = tables.Budget.Find(id) ?? throw Reject.NotFound($"Reservation {id}");
            GoalRules.Load(entry.GoalId, session, tables);
            if (entry.State != BudgetState.Unresolved || (entries.Count > 0 && entry.GoalId != entries[0].GoalId))
            {
                throw Reject.Precondition($"A review names unresolved reservations of one goal; {id} is {entry.State}.");
            }

            entries.Add(entry);
        }

        RequirePaid(ApprovalSubjects.BudgetResolve, OwnerDecisionDigest.Resolve(entries[0].GoalId, reviewed.ReservationIds), context);

        // Nothing is refunded: a reviewed reservation stays charged in full.
        foreach (BudgetEntryRow entry in entries)
        {
            tables.Budget.Write(entry with { State = BudgetState.Reviewed });
        }
    }

    private static void Undo(OperationId operationId, bool wellFormed, Sha256Digest? digest, string outcome, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "Nothing is undone while");
        if (!wellFormed)
        {
            throw Reject.InvalidPayload("An undo restores a before-image that differs from the file it replaces.");
        }

        OperationRow operation = OperationRules.Load(operationId, session, tables);
        if (operation.Kind is not ("write" or "edit") || operation.State != OperationState.Succeeded)
        {
            throw Reject.Precondition($"Only a write or an edit that succeeded is undone; {operationId} is a {operation.Kind} operation, {operation.State}.");
        }

        if (tables.Operations.UndoOutcomeOf(operationId) is { } earlier)
        {
            throw Reject.Precondition($"Operation {operationId} was undone once already ({earlier}); a receipt is undone at most once.");
        }

        RequirePaid(ApprovalSubjects.Undo, digest, context);
        tables.Operations.SetUndoOutcome(operationId, outcome);
    }
}
