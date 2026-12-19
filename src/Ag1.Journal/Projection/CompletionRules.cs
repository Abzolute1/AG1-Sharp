using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// The completion transaction in the journal (design spec P4.4 contract 10; plan revision 35,
/// design notes D1 and D11). When it applies an outcome the journal makes checks 1 to 5 against
/// its own tables, and an outcome is accepted only when it is the one those checks give: <c>goal.completed</c> only
/// when nothing needs review, <c>goal.review_required</c> only with exactly the reasons the checks find, a rejection
/// only for a reason that holds. What needs the files (the recomputed revision, the protected paths) the Host gives
/// in the event, and the journal refuses the outcome that contradicts it. There is no route around a check.
/// </summary>
internal static class CompletionRules
{
    /// <summary>The tool whose operation is the completion transaction.</summary>
    public const string CompleteTool = "complete";

    /// <summary>The longest changed path, in UTF-16 units.</summary>
    public const int MaxPath = 1_024;

    public static void Apply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "The goal of");
        switch (payload)
        {
            case GoalCommitting committing:
                Commit(committing, session, context, tables);
                break;
            case GoalCompleted completed:
                Complete(completed, session, context, tables);
                break;
            case GoalReviewRequired review:
                Review(review, session, context, tables);
                break;
            case GoalCommitRejected rejected:
                Reject(rejected, session, context, tables);
                break;
        }
    }

    private static void Commit(GoalCommitting committing, SessionRow session, in EventContext context, JournalTables tables)
    {
        GoalRow goal = GoalRules.Load(committing.GoalId, session, tables);
        OperationRow operation = OperationRules.Load(committing.OperationId, session, tables);
        if (!string.Equals(operation.Kind, CompleteTool, StringComparison.Ordinal)
            || operation.State != OperationState.Started
            || tables.Goals.GoalOf(operation.OperationId) != goal.GoalId)
        {
            throw Projection.Reject.Precondition($"The completion transaction is a started complete operation of the goal; {operation.OperationId} is a {operation.Kind} operation, {operation.State}.");
        }

        GoalRules.Move(goal, GoalPhase.Verifying, GoalPhase.Committing, context, tables);
    }

    private static void Complete(GoalCompleted completed, SessionRow session, in EventContext context, JournalTables tables)
    {
        GoalRow goal = Committing(completed.GoalId, session, tables);
        List<ReceiptRow> cited = RequireCommittable(goal, completed.Receipts, context, tables);
        if (Reasons(goal, cited, completed.SourceRevision, changedPaths: []) is { Count: > 0 } reasons)
        {
            throw Projection.Reject.Precondition($"Goal {goal.GoalId} cannot complete: the checks find {string.Join(", ", reasons)}, which the user reviews.");
        }

        if (completed.VerifierConfigDigest != goal.VerifierConfigDigest)
        {
            throw Projection.Reject.InvalidPayload($"A completion names the goal's pinned verifier configuration {goal.VerifierConfigDigest}.");
        }

        RequireBaselineFailures(goal, completed.BaselineFailures, tables);
        GoalRules.Move(goal, GoalPhase.Committing, GoalPhase.Completed, context, tables);
    }

    private static void Review(GoalReviewRequired review, SessionRow session, in EventContext context, JournalTables tables)
    {
        GoalRow goal = Committing(review.GoalId, session, tables);
        if (review.ChangedPaths.Distinct(StringComparer.Ordinal).Count() != review.ChangedPaths.Count
            || review.ChangedPaths.Any(static path => path.Length is 0 or > MaxPath))
        {
            throw Projection.Reject.InvalidPayload($"Each changed path is named once and is 1 to {MaxPath} UTF-16 units.");
        }

        List<ReceiptRow> cited = RequireCommittable(goal, review.Receipts, context, tables);
        SortedSet<ReviewReason> found = Reasons(goal, cited, review.SourceRevision, review.ChangedPaths);

        // What the Host finds in the files at the commit (audit of 2026-12-02) a review may name beyond what the tables
        // show: VerifierConfigDrift from the configuration detected again (G1), and VerifierInputsModified, while tests may
        // not change, from a test run that ran fewer tests than the baseline (G2). Either only ever takes the goal to the
        // user; nothing the Host adds can complete it.
        var expected = new SortedSet<ReviewReason>(found);
        if (review.Reasons.Contains(ReviewReason.VerifierConfigDrift))
        {
            expected.Add(ReviewReason.VerifierConfigDrift);
        }

        if (review.Reasons.Contains(ReviewReason.VerifierInputsModified) && !goal.AllowTestChanges)
        {
            expected.Add(ReviewReason.VerifierInputsModified);
        }

        if (expected.Count == 0 || review.Reasons.Count != expected.Count || !expected.SetEquals(review.Reasons))
        {
            throw Projection.Reject.Precondition(
                $"The review of goal {goal.GoalId} names what the checks find, [{string.Join(", ", found)}], and nothing else; it names [{string.Join(", ", review.Reasons)}].");
        }

        // The review's own event is what the user's answer is bound to (D9): its seq is the goal's outcome until answered.
        GoalRow moved = GoalRules.Move(goal, GoalPhase.Committing, GoalPhase.ReviewRequired, context, tables);
        tables.Goals.Write(moved with { OutcomeSeq = context.Seq });
    }

    private static void Reject(GoalCommitRejected rejected, SessionRow session, in EventContext context, JournalTables tables)
    {
        GoalRow goal = Committing(rejected.GoalId, session, tables);

        // A rejection for OperationsPending holds while an operation or a job of the goal has not ended; any other holds
        // only while none has. Rebuilt, a rejection recorded before the audit's G12 was judged by the operations alone.
        bool operations = tables.Goals.CountPending(goal.GoalId) > 0;
        bool jobs = tables.References.LiveJobs(goal.GoalId) > 0;
        bool pending = rejected.Reason == CommitRejection.OperationsPending ? operations || jobs : operations || (!context.Replaying && jobs);
        if (rejected.Reason == CommitRejection.None || pending != (rejected.Reason == CommitRejection.OperationsPending))
        {
            throw Projection.Reject.Precondition(
                $"A rejection of goal {goal.GoalId} names OperationsPending exactly when an operation of it has not ended ({(pending ? "one has not" : "all have")}).");
        }

        GoalRules.Move(goal, GoalPhase.Committing, GoalPhase.Executing, context, tables);
    }

    /// <summary>The goal, which must be one of this session in the completion transaction: an outcome is applied to nothing else.</summary>
    private static GoalRow Committing(GoalId goalId, SessionRow session, JournalTables tables)
    {
        GoalRow goal = GoalRules.Load(goalId, session, tables);
        return goal.Phase == GoalPhase.Committing
            ? goal
            : throw new Domain.Errors.JournalException(
                Domain.Errors.ErrorCodes.IllegalTransition,
                $"Illegal transition: goal {goalId} is {goal.Phase}; an outcome of the completion transaction applies only to a goal that is Committing.");
    }

    /// <summary>
    /// Checks 1 to 3, whose failure rejects the commit rather than leaving it for review: nothing of the goal is still
    /// running; every cited receipt exists, belongs to the goal and passed; and, when the goal pinned verifiers, every
    /// one has a cited receipt that passed. Returns the cited receipts.
    /// </summary>
    private static List<ReceiptRow> RequireCommittable(GoalRow goal, IReadOnlyList<VerificationId> receipts, in EventContext context, JournalTables tables)
    {
        if (Pending(goal, context, tables))
        {
            throw Projection.Reject.Precondition($"An operation or a background job of goal {goal.GoalId} has not ended: the commit is rejected (OperationsPending).");
        }

        if (receipts.Distinct().Count() != receipts.Count)
        {
            throw Projection.Reject.InvalidPayload("Each cited receipt is named once.");
        }

        List<ReceiptRow> cited = [];
        foreach (VerificationId id in receipts)
        {
            // A rigorous verifier's latest failed receipt stands after its third failure, and takes the goal to the owner (2026-12-10).
            cited.Add(tables.Receipts.Find(id) is { } receipt && receipt.GoalId == goal.GoalId
                && (receipt.Status == VerificationStatus.Passed || Subtracted(receipt, tables) || RigorousEscalation.Admits(receipt, goal, context, tables))
                ? receipt
                : throw Projection.Reject.Precondition($"Receipt {id} is neither a passed receipt of goal {goal.GoalId} nor one its baseline subtracts: the commit is rejected (EvidenceMissing)."));
        }

        // Existing journals keep their original rule on replay. A live outcome must include
        // the latest result of every pinned check, even if the writer cites only successes.
        if (context.Replaying)
        {
            List<string> unmet = [.. GoalRules.PinnedIds(goal).Where(verifier => !cited.Any(receipt => string.Equals(receipt.VerifierId, verifier, StringComparison.Ordinal)))];
            if (unmet.Count > 0)
            {
                throw Projection.Reject.Precondition($"Verifiers {string.Join(", ", unmet)} of goal {goal.GoalId} have no cited receipt that passed or that the baseline subtracts: the commit is rejected (VerifierUnmet).");
            }
        }
        else
        {
            RequireLatestResults(goal, cited, tables);
        }

        return cited;
    }

    private static void RequireLatestResults(GoalRow goal, List<ReceiptRow> cited, JournalTables tables)
    {
        // Requirements live in the immutable start event. Do not trust a caller to restate them.
        if (tables.Events.Read(goal.StartedSeq.Value, 1) is not [{ Type: EventTypes.GoalStarted } row] || row.Seq != goal.StartedSeq.Value
            || EventRegistry.Decode(row.Type, row.SchemaVersion, row.Payload) is not GoalStarted started || started.GoalId != goal.GoalId)
        {
            throw Projection.Reject.Precondition($"The requirements of goal {goal.GoalId} could not be read from its start event.");
        }

        foreach (PinnedVerifier pinned in started.Verifiers)
        {
            if (tables.Receipts.LatestId(goal.GoalId, pinned.VerifierId) is not { } latest
                || cited.FirstOrDefault(receipt => receipt.ReceiptId == latest) is not { } result)
            {
                throw Projection.Reject.Precondition($"Goal {goal.GoalId} must cite the latest result for {pinned.VerifierId} (VerifierUnmet).");
            }

            // Baseline subtraction and review escalation remain available for ordinary checks.
            if (result.Status != VerificationStatus.Passed
                && (started.Requirements ?? []).FirstOrDefault(item => string.Equals(item.VerifierId, pinned.VerifierId, StringComparison.Ordinal)) is { } requirement)
            {
                throw Projection.Reject.Precondition($"Requirement {requirement.Id} needs a pass from {pinned.VerifierId}.");
            }
        }
    }

    /// <summary>
    /// Completion check 1: an operation of the goal has not ended, or a background job one of them started is still
    /// intended or running, and keeps changing the files the commit judges (audit of 2026-12-02, G12). Events recorded
    /// before that audit are rebuilt under the operations alone, the rule they were appended under.
    /// </summary>
    private static bool Pending(GoalRow goal, in EventContext context, JournalTables tables) =>
        tables.Goals.CountPending(goal.GoalId) > 0 || (!context.Replaying && tables.References.LiveJobs(goal.GoalId) > 0);

    /// <summary>
    /// Whether a failed test receipt is subtracted (plan revision 60, B4): it carries results, and the goal's first baseline
    /// receipt of the same verifier is a failed test run whose results have the same counts and name every test it names.
    /// </summary>
    public static bool Subtracted(ReceiptRow receipt, JournalTables tables) =>
        receipt is { Kind: VerifierKind.Test, Status: VerificationStatus.Failed, Results: { } results, GoalId: { } goal }
        && tables.Receipts.ListGoal(goal).FirstOrDefault(baseline => baseline.Baseline && string.Equals(baseline.VerifierId, receipt.VerifierId, StringComparison.Ordinal)) is
        { Kind: VerifierKind.Test, Status: VerificationStatus.Failed, Results: { } atBaseline }
        && results.IsSubtractedBy(atBaseline);

    /// <summary>Checks 3 to 6, as far as they leave the goal for the user's review: what the reasons must be.</summary>
    private static SortedSet<ReviewReason> Reasons(GoalRow goal, List<ReceiptRow> cited, Domain.Primitives.Sha256Digest sourceRevision, IReadOnlyList<string> changedPaths)
    {
        var reasons = new SortedSet<ReviewReason>();
        if (GoalRules.PinnedIds(goal).Count == 0)
        {
            reasons.Add(ReviewReason.NoVerifier);
        }

        if (cited.Any(receipt => receipt.VerifierConfigDigest != goal.VerifierConfigDigest))
        {
            reasons.Add(ReviewReason.VerifierConfigDrift);
        }

        if (cited.Any(receipt => receipt.SourceRevisionAfter != sourceRevision || receipt.SourceRevisionBefore != receipt.SourceRevisionAfter))
        {
            reasons.Add(ReviewReason.SourceDrift);
        }

        if (changedPaths.Count > 0 && !goal.AllowTestChanges)
        {
            reasons.Add(ReviewReason.VerifierInputsModified);
        }

        // A cited rigorous receipt that did not pass was admitted only as the owner's to judge (2026-12-10).
        reasons.UnionWith(cited.Where(static receipt => receipt.Status != VerificationStatus.Passed && RigorousEscalation.IsRigorous(receipt.Kind)).Select(static receipt => RigorousEscalation.ReasonOf(receipt.Kind)));
        return reasons;
    }

    /// <summary>Check 7, informational: a baseline failure is a baseline receipt of the goal that did not pass.</summary>
    private static void RequireBaselineFailures(GoalRow goal, IReadOnlyList<VerificationId> failures, JournalTables tables)
    {
        if (failures.Distinct().Count() != failures.Count
            || failures.Any(id => tables.Receipts.Find(id) is not { Baseline: true } receipt || receipt.GoalId != goal.GoalId || receipt.Status == VerificationStatus.Passed))
        {
            throw Projection.Reject.InvalidPayload($"A baseline failure is a baseline receipt of goal {goal.GoalId} that did not pass, named once.");
        }
    }
}
