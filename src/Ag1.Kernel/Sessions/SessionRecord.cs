using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// What a session's own events say about it, held in memory by the actor that owns the session (design spec
/// §7.1 CO-2). It is changed only by applying an event that the journal has accepted, so it never knows
/// something the journal does not; after a restart it is rebuilt by applying the stream again.
/// </summary>
internal sealed class SessionRecord
{
    private readonly Dictionary<OperationId, OperationRecord> _operations = [];
    private readonly List<OperationRecord> _proposed = [];
    private readonly Dictionary<OperationId, VerificationRecorded> _receipts = [];
    private readonly List<VerificationRecorded> _receiptOrder = [];
    private GoalRecord? _goal;
    private readonly Dictionary<Sha256Digest, OperationRecord> _byKey = [];

    public SessionRecord(SessionId sessionId)
    {
        SessionId = sessionId;
        Stream = StreamId.ForSession(sessionId);
    }

    public SessionId SessionId { get; }

    public StreamId Stream { get; }

    /// <summary>The stream version after the last applied event.</summary>
    public StreamVersion Version { get; set; }

    public WorkspaceId WorkspaceId { get; private set; }

    public SessionState State { get; private set; } = SessionState.Active;

    public long WorkspaceMutationSeq { get; private set; }

    public PolicyRevision PolicyRevision { get; private set; }

    /// <summary>The session's own mode, its access level; null when it follows the policy's (revision 19, B-P3-07; changed by <c>session.mode_changed</c>).</summary>
    public SessionMode? Mode { get; private set; }

    /// <summary>Whether the user allowed a command the sandbox blocked to run with full rights for the rest of the session (2026-12-03).</summary>
    public bool FullRightsAllowed { get; private set; }

    /// <summary>The sites (origins) the user allowed web fetches to for the rest of the session (2026-12-03).</summary>
    public IReadOnlySet<string> AllowedSites => _sites;

    private readonly HashSet<string> _sites = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A yes for the rest of the session: to one site, or, with none named, to running blocked commands with full rights.</summary>
    private void Allow(string? site)
    {
        if (site is null)
        {
            FullRightsAllowed = true;
        }
        else
        {
            _sites.Add(site);
        }
    }

    /// <summary>A child's parent's mode, which it runs under; its own session has none (plan revision 52, T2).</summary>
    public SessionMode? InheritedMode { get; set; }

    /// <summary>The children this session spawned (plan revision 52, T10).</summary>
    public SubagentsRecord Subagents { get; } = new();

    public bool Tainted { get; private set; }

    /// <summary>Where its taint came from, for an approver (plan revision 83, C28); never decided on.</summary>
    public IReadOnlyList<string> TaintSources => _taintSources.Sources;

    private readonly TaintSourceList _taintSources = new();

    public List<TurnRecord> Turns { get; } = [];

    /// <summary>The turn that has started and not ended, if there is one.</summary>
    public TurnRecord? OpenTurn => Turns.Count > 0 && Turns[^1].Outcome is null ? Turns[^1] : null;

    public IReadOnlyCollection<OperationRecord> Operations => _operations.Values;

    /// <summary>What the session's events say about its context (§7.12).</summary>
    public ContextRecord Context { get; } = new();

    /// <summary>The configuration key the session's requests are compiled under; null before the first.</summary>
    public Sha256Digest? ContextKey => Context.Key;

    /// <summary>The reduction ledger under the current key: the rung of every message that is not sent as written.</summary>
    public IReadOnlyDictionary<long, Rung> Ledger => Context.Ledger;

    /// <summary>The messages of the conversation that are recorded, by position: each as it was written, by the digest it is stored under.</summary>
    public IReadOnlyList<RecordedMessage> Messages => Context.Messages;

    /// <summary>The session's task state, focus and todo list (P4.4 contract 2).</summary>
    public CognitionRecord Cognition { get; } = new();

    /// <summary>The session's token-estimate calibration (P5.4 contract 10; plan revision 65).</summary>
    public CalibrationRecord Calibration { get; } = new();

    /// <summary>How good the session's token estimates were: the anchor of the next one and the pairs the margin is sized from (audit 2026-12-02, V13).</summary>
    public EstimateRecord Estimates { get; } = new();

    /// <summary>The session's working memory and the signals Auto decides it from (context pass 2B).</summary>
    public WorkingRecord Working { get; } = new();

    /// <summary>The session's artifacts and their leases (P4.4 contract 6).</summary>
    public ArtifactShelf Shelf { get; } = new();

    /// <summary>The replies offered to the owner that wait for an answer (the decision card of 2026-12-10).</summary>
    public OfferRecord Offers { get; } = new();

    /// <summary>The journal's sequence number of the last event of this session's stream that was applied.</summary>
    public long LastSeq { get; private set; }

    /// <summary>The session's open episode: its id, title and the sequence number of its <c>episode.opened</c>; null when none is open.</summary>
    public (EpisodeId Id, string Title, long OpenedSeq)? OpenEpisode { get; private set; }

    /// <summary>The markers of the request that was compiled last.</summary>
    public IReadOnlyList<MarkerRecord> Markers => Context.Markers;

    /// <summary>The digest of the stored form that stands in a reduced message's place; null when nothing does.</summary>
    public Sha256Digest? FormDigest(long messageSeq) => Context.FormDigest(messageSeq);

    /// <summary>The artifacts recorded for the message at <paramref name="messageSeq"/>.</summary>
    public IReadOnlyList<ArtifactRecorded> Artifacts(long messageSeq) => Context.Artifacts(messageSeq);

    public OperationRecord? FindByKey(Sha256Digest idempotencyKey) => _byKey.GetValueOrDefault(idempotencyKey);

    public OperationRecord Operation(OperationId id) => _operations[id];

    /// <summary>The session's background jobs (plan revision 51).</summary>
    public JobsRecord Jobs { get; } = new();

    /// <summary>The operation <paramref name="id"/> of this session; null when it has none of that id.</summary>
    public OperationRecord? FindOperation(OperationId id) => _operations.GetValueOrDefault(id);

    /// <summary>The session's latest goal, ended or not; null when it has had none (plan revision 43, G1).</summary>
    public GoalRecord? Goal => _goal;

    /// <summary>The compaction reserved and not yet activated or abandoned, when there is one (schema 6, D13).</summary>
    public CompactionId? OpenCompaction { get; private set; }

    /// <summary>The summary of the latest activated compaction and the last message it covers; null when there is none.</summary>
    public (ArtifactId Summary, long CutSeq)? Compaction => Context.Compaction;

    /// <summary>The session's repetition guard (plan revision 47, 8c).</summary>
    public GuardRecord Guard { get; } = new();

    /// <summary>The session's goal while it has not ended; null otherwise.</summary>
    public GoalRecord? ActiveGoal => _goal is { Ended: false } active ? active : null;

    /// <summary>The session's verification receipts, in the order they were recorded.</summary>
    public IReadOnlyList<VerificationRecorded> Receipts => _receiptOrder;

    /// <summary>The verification receipt a <c>check</c> operation recorded, or null (P4.4 contract 8).</summary>
    public VerificationRecorded? ReceiptOf(OperationId operation) => _receipts.GetValueOrDefault(operation);

    /// <summary>The session's operations, newest proposed first.</summary>
    public IEnumerable<OperationRecord> NewestOperations => Enumerable.Range(0, _proposed.Count).Select(index => _proposed[_proposed.Count - 1 - index]);

    /// <summary>
    /// Applies one accepted event of this session's stream; <paramref name="occurredUtc"/> is the time the journal
    /// stamped on it, <paramref name="seq"/> its sequence number in the journal and <paramref name="epoch"/> the writer epoch it
    /// was written in, by which the goal's clock leaves out the hours the Host was stopped.
    /// </summary>
    public void Apply(EventPayload payload, DateTimeOffset occurredUtc = default, long seq = 0, long epoch = 0)
    {
        Observe(payload, occurredUtc, seq, epoch);
        Estimates.Apply(payload, Calibration.Effective);
        Context.Observe(payload);
        switch (payload)
        {
            case SessionCreated created:
                WorkspaceId = created.WorkspaceId;
                PolicyRevision = created.PolicyRevision;
                Mode = created.Mode;
                break;
            case SessionSuspended or SessionResumed or SessionClosed:
                State = payload switch { SessionSuspended => SessionState.Suspended, SessionClosed => SessionState.Closed, _ => SessionState.Active };
                break;
            case SessionWorkspaceMutated:
                WorkspaceMutationSeq++;
                break;
            case SessionPolicyChanged changed:
                PolicyRevision = changed.PolicyRevision;
                break;
            case SessionTainted tainted:
                Tainted = true;
                _taintSources.Add(tainted.Source);
                break;
            case TurnStarted started:
                Turns.Add(new TurnRecord(started.TurnId, started.Prompt));
                ActiveGoal?.TurnStarted();
                break;
            case TurnModelRequested or TurnRetryScheduled:
                // A request that overflowed the provider's context is compiled again under its number: it counts once (V5).
                Turns[^1].RequestsSent += payload is TurnModelRequested ? 1 : payload is TurnRetryScheduled { Class: Domain.Errors.ErrorClass.Capacity } ? -1 : 0;
                break;
            case TurnModelResponded responded:
                Turns[^1].Responses.Add((responded.Response, responded.Stop));
                break;
            case ArtifactRecorded or ContextRecorded or ContextMigrated or ContextReduced or ContextRebased or ContextCompiled:
                Shelf.Apply(payload, occurredUtc);
                Context.Apply(payload);
                break;
            case LeaseGranted or LeaseReleased:
                Shelf.Apply(payload, occurredUtc);
                break;
            case VerificationRecorded recorded:
                _receipts[recorded.OperationId] = recorded;
                _receiptOrder.Add(recorded);
                ActiveGoal?.Receipt(recorded);
                Shelf.Apply(payload, occurredUtc);
                break;
            case GoalStarted started:
                _goal = new GoalRecord(started, occurredUtc, epoch);
                break;
            case BudgetReserved or BudgetSettled or BudgetUnresolved or BudgetReviewed:
                _goal?.Ledger.Apply(payload);
                break;
            case GuardObserved or GuardBlocked or GuardCleared:
                ApplyToGuard(payload, occurredUtc);
                break;
            case CompactionReserved or CompactionActivated or CompactionAbandoned:
                ApplyToCompaction(payload);
                break;
            case EventPayload when GoalRecord.IsGoalEvent(payload):
                _goal?.Apply(payload, seq);
                break;
            case EpisodeOpened opened:
                OpenEpisode = (opened.EpisodeId, opened.Title, seq);
                break;
            case EpisodeClosed closed when OpenEpisode is { } open && open.Id == closed.EpisodeId:
                OpenEpisode = null;
                break;
            case TurnEnded ended:
                Turns[^1].Outcome = ended.Outcome;
                ActiveGoal?.Count(ended);
                break;
            case TaskAdded or TaskUpdated or TaskResolved or TaskSuperseded or TaskFocusSet or TodoAdded or TodoUpdated:
                Cognition.Apply(payload);
                break;
            default:
                ApplyToOperation(payload);
                break;
        }
    }

    /// <summary>
    /// A compaction event (schema 6, D13; plan revision 48, C1): the reservation that is open, and the summary that
    /// stands for every message up to the cut, which the ledger then puts at R7 as the journal does.
    /// </summary>
    /// <summary>What the session measures of its own context: the calibration, the estimates' errors, the working memory's signals.</summary>
    private void ApplyToCompaction(EventPayload payload)
    {
        switch (payload)
        {
            case CompactionReserved reserved:
                OpenCompaction = reserved.CompactionId;
                break;
            case CompactionAbandoned:
                OpenCompaction = null;
                break;
            case CompactionActivated activated:
                OpenCompaction = null;
                Context.Activated(activated);
                break;
        }
    }

    /// <summary>A guard event: the guard's record, and a block counted against the active goal (schema 6, D7).</summary>
    /// <summary>Notes where the journal stands, calibrates, and moves the goal's clock on by one event of the stream (plan departure of 2026-12-03).</summary>
    private void Observe(EventPayload payload, DateTimeOffset occurredUtc, long seq, long epoch)
    {
        LastSeq = Math.Max(LastSeq, seq);
        Calibration.Apply(payload);
        Working.Apply(payload, occurredUtc);
        Offers.Apply(payload);
        if (payload is not GoalStarted)
        {
            _goal?.Clock.Step(EventRegistry.DescriptorOf(payload).Type, epoch, occurredUtc);
        }
    }

    private void ApplyToGuard(EventPayload payload, DateTimeOffset occurredUtc)
    {
        Guard.Apply(payload, occurredUtc);
        if (payload is GuardBlocked)
        {
            ActiveGoal?.CountBlock();
        }
    }

    private void ApplyToOperation(EventPayload payload)
    {
        switch (payload)
        {
            case OpProposed proposed:
                // The journal tags every operation proposed while a goal is active with it (schema 6, D1).
                ActiveGoal?.Track(proposed.OperationId);
                var record = new OperationRecord(proposed.OperationId, proposed.Kind, proposed.IdempotencyKey, proposed.ActionDigest);
                _operations[record.Id] = record;
                _proposed.Add(record);
                _byKey[record.IdempotencyKey] = record;
                break;
            case OpApprovalRequired required:
                _operations[required.OperationId].State = OperationState.AwaitingApproval;
                break;
            case OpAuthorized authorized:
                _operations[authorized.OperationId].State = OperationState.Authorized;
                _operations[authorized.OperationId].Basis = authorized.Basis;
                break;
            case OpDenied denied:
                End(denied.OperationId, OperationState.Denied, denied.Reason);
                break;
            case OpExpired expired:
                End(expired.OperationId, OperationState.Expired, reason: null);
                break;
            case OpVoided voided:
                End(voided.OperationId, OperationState.Voided, voided.Reason.ToString());
                break;
            case OpStarted started:
                OperationRecord running = _operations[started.OperationId];

                // Until an operation of the goal that can change the workspace starts, its receipts may be baselines (R8;
                // audit G3), and each check counts the changes started before it, so that its receipt's currency is known (G8).
                ActiveGoal?.OperationStarted(running.Id, running.Kind);

                running.State = OperationState.Started;
                running.Effect = EffectCertainty.Unknown;
                running.TargetBefore = started.TargetBefore;
                running.TargetIntended = started.TargetIntended;
                break;
            default:
                ApplySettlement(payload);
                break;
        }
    }

    private void ApplySettlement(EventPayload payload)
    {
        switch (payload)
        {
            case OpSucceeded succeeded:
                Settle(succeeded.OperationId, OperationState.Succeeded, succeeded.Effect, succeeded.ResultDigest, reason: null);
                break;
            case OpFailed failed:
                Settle(failed.OperationId, OperationState.Failed, failed.Effect, failed.ResultDigest, failed.ErrorCode);
                break;
            case OpCancelled cancelled:
                Settle(cancelled.OperationId, OperationState.Cancelled, cancelled.Effect, result: null, reason: null);
                break;
            case OpInterrupted interrupted:
                Settle(interrupted.OperationId, OperationState.Interrupted, interrupted.Effect, result: null, reason: null);
                break;
            case OpEffectResolved resolved:
                OperationRecord record = _operations[resolved.OperationId];
                record.Effect = resolved.Effect;
                record.EffectResolved = true;
                Jobs.Settled(record.Id, record.State, record.Effect);
                break;
            case JobIntent or JobRunning or JobExited or JobUnknown:
                Jobs.Apply(payload);
                break;
            case SubagentSpawned or SubagentRunning or SubagentCheckpointed or SubagentCompleted or SubagentFailed or SubagentCancelled or SubagentSuspended:
                Subagents.Apply(payload);
                break;
            case UndoCompleted completed:
                _operations[completed.OperationId].UndoOutcome = "Completed";
                break;
            case UndoNotApplied notApplied:
                _operations[notApplied.OperationId].UndoOutcome = "NotApplied";
                break;
            case SessionModeChanged changed:
                Mode = changed.Mode;
                break;
            case ApprovalGranted { ForSession: true } granted:
                Allow(granted.Site);
                break;
            default:

                // Approvals, tickets and the steps of a model request are driven by the code that appends them;
                // nothing later reads them back from here.
                break;
        }
    }

    private void End(OperationId id, OperationState state, string? reason)
    {
        OperationRecord record = _operations[id];
        record.State = state;
        record.Reason = reason;
    }

    private void Settle(OperationId id, OperationState state, EffectCertainty effect, Sha256Digest? result, string? reason)
    {
        OperationRecord record = _operations[id];
        record.State = state;
        record.Effect = effect;
        record.ResultDigest = result;
        record.Reason = reason;
        Jobs.Settled(id, state, effect);
    }
}
