using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// A session's goal as its journal events state it (P4.4 contract 1; plan revision 43, G1): its spec, its phase as the
/// goal phase machine moves it, the verifiers it pinned, and how many operations of it that can change the workspace
/// have started, before and after each of its checks.
/// The journal checks every move; this record only follows the events it accepted.
/// </summary>
internal sealed class GoalRecord
{
    public GoalRecord(GoalStarted started, DateTimeOffset startedUtc = default, long epoch = 0)
    {
        Started = started;
        StartedUtc = startedUtc;
        Clock = new GoalClock(startedUtc, epoch);
        Ledger = new Goals.BudgetLedger(started.Budgets);
        Phase = GoalMachine.Next(GoalPhase.Draft, started.Mode == GoalMode.PlanFirst ? GoalTrigger.StartPlanFirst : GoalTrigger.StartDirect).State;
        Plan = new Goals.PlanBook(started.GoalId);
    }

    /// <summary>Its plan: the draft, the accepted plan and its revisions, each step's checks (2026-12-10).</summary>
    public Goals.PlanBook Plan { get; }

    /// <summary>When the journal stamped its start, from which its wall clock runs (plan revision 47, B6).</summary>
    public DateTimeOffset StartedUtc { get; }

    /// <summary>The time its wall-clock budget counts: while the Host runs and its session is at work (plan departure of 2026-12-03).</summary>
    public GoalClock Clock { get; }

    /// <summary>Its budget ledger (B1).</summary>
    public Goals.BudgetLedger Ledger { get; }

    /// <summary>How many calls the repetition guard blocked since the goal started or last resumed (schema 6, D7).</summary>
    public int GuardBlocks { get; private set; }

    /// <summary>The repetition guard blocked a call of the goal.</summary>
    public void CountBlock() => GuardBlocks++;

    /// <summary>Why it is stalled, while it is; null while the owner has it paused (row D-P8-115).</summary>
    public StallReason? StallReason { get; private set; }

    /// <summary>Whether admission of an automatic turn caused this pause.</summary>
    public bool ContinuationRefused { get; private set; }

    /// <summary>Whether the goal is paused and can be resumed without changing its budget.</summary>
    public bool Paused => Phase == GoalPhase.Stalled && StallReason is null;

    /// <summary>The event that started it: the spec, the pinned verifiers, the config digest, the baseline.</summary>
    public GoalStarted Started { get; }

    /// <summary>The goal.</summary>
    public GoalId Id => Started.GoalId;

    /// <summary>Its phase.</summary>
    public GoalPhase Phase { get; private set; }

    /// <summary>Whether it has ended: completed or abandoned.</summary>
    public bool Ended => GoalMachine.IsTerminal(Phase);

    /// <summary>
    /// Whether an operation of it that can change the workspace has started (<see cref="ChangesWorkspace"/>); until then a
    /// receipt that ran on the goal's starting revision is a baseline (R8; audit of 2026-12-02, G3).
    /// </summary>
    public bool Mutated => Changes > 0;

    /// <summary>How many operations of it that can change the workspace have started.</summary>
    public int Changes { get; private set; }

    private readonly Dictionary<OperationId, int> _checkStarts = [];
    private readonly Dictionary<VerificationId, int> _receiptChanges = [];

    /// <summary>
    /// Whether an operation of <paramref name="kind"/> can change the workspace: the journal's list of such kinds. A
    /// <c>check</c> is not one; its own run is judged by the revisions its receipt carries.
    /// </summary>
    public static bool ChangesWorkspace(string kind) => kind is "write" or "edit" or "shell" or "job" or "task" or "mcp_call" or "undo.restore";

    /// <summary>
    /// Whether an operation of this goal that can change the workspace started after the check of
    /// <paramref name="receipt"/> began (G8), so that the receipt is stale whatever the commit's revision shows. What
    /// changed the files by any other route the commit finds by the revision; this is what the tail and a
    /// <c>complete</c> can say before it.
    /// </summary>
    public bool ChangedSince(VerificationRecorded receipt) =>
        !_receiptChanges.TryGetValue(receipt.ReceiptId, out int changes) || changes != Changes;

    private readonly List<OperationId> _operations = [];

    /// <summary>The operations proposed while the goal was active, which completion check 1 counts (plan revision 46, T2).</summary>
    public IReadOnlyList<OperationId> Operations => _operations;

    /// <summary>An operation was proposed under the goal.</summary>
    public void Track(OperationId operation) => _operations.Add(operation);

    /// <summary>The goal's verifier configuration, pinned at its start.</summary>
    public Sha256Digest ConfigDigest => Started.VerifierConfigDigest;

    /// <summary>The review the goal waits on, and the seq of its event, while it is under review (T3).</summary>
    public GoalReviewRequired? Review { get; private set; }

    /// <summary>The seq of <see cref="Review"/>'s event; 0 when it is not under review.</summary>
    public long ReviewSeq { get; private set; }

    /// <summary>Whether the user returned the goal to the work after its review, and it has not been committed since (R7).</summary>
    public bool Returned { get; private set; }

    /// <summary>The plan waiting for the user's answer, when there is one.</summary>
    public PlanId? SubmittedPlan { get; private set; }

    /// <summary>The last stall triple a turn of the goal ended with, and how many turns in a row ended with it (R10).</summary>
    public (Sha256Digest Source, Sha256Digest Verification, Sha256Digest Progress)? StallTriple { get; private set; }

    /// <summary>How many turns in a row ended with <see cref="StallTriple"/>.</summary>
    public int StallCount { get; private set; }

    /// <summary>
    /// How many turns it has had: the turn that started it, and each started since (plan revision 171), as <c>goal.read</c> counts them.
    /// </summary>
    public int Turns { get; private set; } = 1;

    /// <summary>A turn started while the goal was the session's.</summary>
    public void TurnStarted() => Turns++;

    /// <summary>An operation of the goal of <paramref name="kind"/> started: a change of the workspace, or the start of a check.</summary>
    public void OperationStarted(OperationId operation, string kind)
    {
        if (ChangesWorkspace(kind))
        {
            Changes++;
        }
        else if (kind is "check")
        {
            _checkStarts[operation] = Changes;
        }
    }

    /// <summary>A receipt of the goal was recorded: it is current while nothing that can change the workspace starts after its check began.</summary>
    public void Receipt(VerificationRecorded receipt)
    {
        if (receipt.GoalId != Id)
        {
            return;
        }

        _latest[receipt.VerifierId] = receipt;
        if (receipt.Status != VerificationStatus.Passed)
        {
            // Each revision of the work counts once, by its first failed receipt (2026-12-11): a run on unchanged work is no new attempt.
            if (!_failures.TryGetValue(receipt.VerifierId, out Dictionary<Sha256Digest, VerificationId>? judged))
            {
                _failures[receipt.VerifierId] = judged = [];
            }

            judged.TryAdd(receipt.SourceRevisionBefore, receipt.ReceiptId);
        }

        if (_checkStarts.Remove(receipt.OperationId, out int changes))
        {
            _receiptChanges[receipt.ReceiptId] = changes;
        }
    }

    /// <summary>The latest receipt of the goal of <paramref name="verifierId"/>; null when it has none.</summary>
    public VerificationRecorded? LatestReceipt(string verifierId) => _latest.GetValueOrDefault(verifierId);

    private readonly Dictionary<string, VerificationRecorded> _latest = new(StringComparer.Ordinal);

    /// <summary>
    /// How many different revisions of the work <paramref name="verifierId"/> failed on since the goal started or the owner last returned it
    /// (2026-12-10; one per revision since 2026-12-11): the count the escalation of a rigorous check reads, as the journal derives it from the
    /// receipts' seqs and their revisions before the run.
    /// </summary>
    public int FailuresSinceReturn(string verifierId) => _failures.GetValueOrDefault(verifierId)?.Count ?? 0;

    /// <summary>
    /// The counted failure of <paramref name="verifierId"/> on the revision <paramref name="revision"/> since the start or the last return;
    /// null when there is none.
    /// </summary>
    public VerificationId? CountedFailure(string verifierId, Sha256Digest revision) =>
        _failures.GetValueOrDefault(verifierId) is { } judged && judged.TryGetValue(revision, out VerificationId first) ? first : null;

    private readonly Dictionary<string, Dictionary<Sha256Digest, VerificationId>> _failures = new(StringComparer.Ordinal);

    /// <summary>
    /// Counts a turn's end as the journal does (R10): the same triple adds one, another starts again at one, and a turn
    /// without one (an interrupted turn) leaves the count.
    /// </summary>
    public void Count(TurnEnded ended)
    {
        if (ended is not { SourceRevision: { } source, VerificationStatus: { } verification, Progress: { } progress })
        {
            return;
        }

        StallCount = StallTriple == (source, verification, progress) ? StallCount + 1 : 1;
        StallTriple = (source, verification, progress);
    }

    /// <summary>The count a turn ending with this triple brings the goal to.</summary>
    public int CountWith((Sha256Digest Source, Sha256Digest Verification, Sha256Digest Progress) triple) => StallTriple == triple ? StallCount + 1 : 1;

    /// <summary>Applies one of the goal's own events, the one at <paramref name="seq"/>; an event of another goal is not this record's.</summary>
    public void Apply(EventPayload payload, long seq = 0)
    {
        Plan.Apply(payload);
        if (MoveOf(payload) is not { } found || found.Goal != Id || !GoalMachine.Next(Phase, found.Trigger).TryGetState(out GoalPhase next))
        {
            return;
        }

        Phase = next;
        ContinuationRefused = payload is GoalPaused { ContinuationRefused: true };
        StallReason = payload is GoalStalled stalled ? stalled.Reason : null;
        (Review, ReviewSeq) = payload is GoalReviewRequired required ? (required, seq) : (null, 0);
        if (found.Trigger == GoalTrigger.ReturnReview)
        {
            // The owner's return starts the count of a rigorous check's failures again (2026-12-10).
            _failures.Clear();
        }

        Returned = found.Trigger switch
        {
            GoalTrigger.ReturnReview => true,
            GoalTrigger.Commit => false,
            _ => Returned,
        };
        if (found.Trigger == GoalTrigger.Resume)
        {
            // A resumed goal starts its counts again (schema 6, D7), under the new limits a resume may give it (row D-P8-115).
            StallTriple = null;
            StallCount = 0;
            GuardBlocks = 0;
            if (payload is GoalResumed { Budgets: { } limits })
            {
                Ledger.Limits = limits;
            }
        }

        SubmittedPlan = payload switch
        {
            GoalPlanSubmitted submitted => submitted.PlanId,
            _ when next == GoalPhase.PlanSubmitted => SubmittedPlan,
            _ => null,
        };
    }

    /// <summary>The phase goal <paramref name="goal"/> has after <paramref name="payload"/> when it had <paramref name="phase"/>.</summary>
    public static GoalPhase After(GoalPhase phase, GoalId goal, EventPayload payload) =>
        MoveOf(payload) is { } found && found.Goal == goal && GoalMachine.Next(phase, found.Trigger).TryGetState(out GoalPhase next) ? next : phase;

    private static (GoalId Goal, GoalTrigger Trigger)? MoveOf(EventPayload payload) => payload switch
    {
        GoalPlanSubmitted submitted => (submitted.GoalId, GoalTrigger.SubmitPlan),
        PlanAccepted accepted => (accepted.GoalId, GoalTrigger.AcceptPlan),
        PlanRejected rejected => (rejected.GoalId, GoalTrigger.RejectPlan),
        GoalVerifying verifying => (verifying.GoalId, GoalTrigger.Verify),
        GoalExecuting executing => (executing.GoalId, GoalTrigger.Execute),
        GoalCommitting committing => (committing.GoalId, GoalTrigger.Commit),
        GoalCompleted completed => (completed.GoalId, GoalTrigger.Complete),
        GoalReviewRequired review => (review.GoalId, GoalTrigger.RequireReview),
        GoalCommitRejected rejected => (rejected.GoalId, GoalTrigger.RejectCommit),
        GoalStalled stalled => (stalled.GoalId, GoalTrigger.Stall),
        GoalPaused paused => (paused.GoalId, GoalTrigger.Stall),
        GoalResumed resumed => (resumed.GoalId, GoalTrigger.Resume),
        GoalReviewAccepted accepted => (accepted.GoalId, GoalTrigger.AcceptReview),
        GoalReviewReturned returned => (returned.GoalId, GoalTrigger.ReturnReview),
        GoalAbandoned abandoned => (abandoned.GoalId, GoalTrigger.Abandon),
        _ => null,
    };

    /// <summary>Whether <paramref name="payload"/> is an event of a goal's own family.</summary>
    public static bool IsGoalEvent(EventPayload payload) => payload is GoalPlanSubmitted or PlanAccepted or PlanRejected or GoalVerifying or GoalExecuting
        or GoalCommitting or GoalCompleted or GoalReviewRequired or GoalCommitRejected or GoalStalled or GoalPaused or GoalResumed or GoalReviewAccepted
        or GoalReviewReturned or GoalAbandoned or PlanDrafted or PlanRevised or PlanStepChecked;
}
