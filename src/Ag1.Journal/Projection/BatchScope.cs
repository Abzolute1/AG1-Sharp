using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Projection;

/// <summary>
/// Tracks, within one batch, each consumed ticket and approval until the event it authorises arrives. A
/// consumption that is not followed, in the same batch, by its <c>op.started</c> or <c>op.authorized</c> rejects
/// the batch: authority is never spent without the action it pays for (design spec §6.4, layer 2). In the same
/// way a reduction or a rebase of a session's context must be followed, in its batch, by the
/// <c>context.compiled</c> of the request it was made for (§7.12.2), and a message that was produced in a
/// session whose conversation is recorded must be followed, in its batch, by its recording (§7.12.5, CV-8). A
/// host-control approval of <c>policy.set</c> or <c>workspace.grant</c> that is consumed must be followed, in its
/// batch, by the change it pays for: a <c>policy.*</c> event or <c>workspace.granted</c> (plan revision 25). A goal that
/// reaches a stall condition must stall in its batch (schema 6, D7 and D10), and the repetition guard is cleared only
/// in the batch of a successful mutation.
/// </summary>
internal sealed class BatchScope
{
    private readonly HashSet<(TicketId Ticket, OperationId Operation)> _tickets = [];
    private readonly HashSet<(ApprovalId Approval, OperationId Operation)> _approvals = [];
    private readonly HashSet<(TurnId Turn, int Request)> _contexts = [];
    private readonly HashSet<TurnId> _migrations = [];
    private readonly HashSet<TurnId> _produced = [];
    private readonly HashSet<string> _controls = new(StringComparer.Ordinal);
    private readonly Dictionary<GoalId, StallReason> _stalls = [];
    private readonly List<(string Subject, Sha256Digest Digest)> _decisions = [];
    private readonly HashSet<OperationId> _settled = [];

    /// <summary>The stream version the batch was appended expecting, when it named one (schema 6, a compaction's activation).</summary>
    public long? ExpectedVersion { get; init; }

    /// <summary>Whether a <c>write</c> or <c>edit</c> operation succeeded earlier in this batch (schema 6, the repetition guard).</summary>
    public bool Mutated { get; private set; }

    /// <summary>A <c>write</c> or <c>edit</c> operation succeeded in this batch.</summary>
    public void MutationSucceeded() => Mutated = true;

    /// <summary><paramref name="operation"/> succeeded or failed in this batch (plan revision 41, R5).</summary>
    public void OperationSettled(OperationId operation) => _settled.Add(operation);

    /// <summary>Whether <paramref name="operation"/> succeeded or failed earlier in this batch.</summary>
    public bool SettledHere(OperationId operation) => _settled.Contains(operation);

    /// <summary>The goal reached the stall condition <paramref name="reason"/>; a <c>goal.stalled</c> of it must follow in this batch.</summary>
    public void StallOwed(GoalId goal, StallReason reason) => _stalls.TryAdd(goal, reason);

    /// <summary>The goal stalled: it stops, which answers every stall condition it reached.</summary>
    public void StallApplied(GoalId goal) => _stalls.Remove(goal);

    public void TicketConsumed(TicketId ticket, OperationId operation) => _tickets.Add((ticket, operation));

    public void ApprovalConsumed(ApprovalId approval, OperationId operation) => _approvals.Add((approval, operation));

    /// <summary>Uses up the consumption of <paramref name="ticket"/> for <paramref name="operation"/>; false when there was none.</summary>
    public bool TryDischargeTicket(TicketId ticket, OperationId operation) => _tickets.Remove((ticket, operation));

    /// <summary>Uses up the consumption of <paramref name="approval"/> for <paramref name="operation"/>; false when there was none.</summary>
    public bool TryDischargeApproval(ApprovalId approval, OperationId operation) => _approvals.Remove((approval, operation));

    /// <summary>An owner decision's approval of <paramref name="subject"/> for <paramref name="digest"/> was consumed; exactly that decision must follow.</summary>
    public void DecisionConsumed(string subject, Sha256Digest digest) => _decisions.Add((subject, digest));

    /// <summary>
    /// Uses up one consumed approval of <paramref name="subject"/> whose digest is <paramref name="digest"/>, or of any
    /// digest when it is null; false when there is none.
    /// </summary>
    public bool TryDischargeDecision(string subject, Sha256Digest? digest)
    {
        int index = _decisions.FindIndex(d => string.Equals(d.Subject, subject, StringComparison.Ordinal) && (digest is null || d.Digest == digest));
        if (index < 0)
        {
            return false;
        }

        _decisions.RemoveAt(index);
        return true;
    }

    /// <summary>A host-control approval of <paramref name="subject"/> was consumed; its change must follow.</summary>
    public void ControlConsumed(string subject) => _controls.Add(subject);

    /// <summary>A change of <paramref name="subject"/> was applied, paying for every consumption of that subject before it.</summary>
    public void ControlApplied(string subject) => _controls.Remove(subject);

    /// <summary>The context of <paramref name="request"/> was reduced or rebased; its compile must follow.</summary>
    public void ContextChanged(TurnId turn, int request) => _contexts.Add((turn, request));

    /// <summary>
    /// Whether a compaction was activated earlier in this batch (audit 2026-12-02, V2): its rebase stands in the activation's
    /// batch, and the compile it was made for follows in a batch of its own.
    /// </summary>
    public bool CompactionActivated { get; private set; }

    /// <summary>A compaction was activated in this batch.</summary>
    public void CompactionWasActivated() => CompactionActivated = true;

    /// <summary>The compile of <paramref name="request"/> arrived.</summary>
    public void ContextCompiled(TurnId turn, int request) => _contexts.Remove((turn, request));

    /// <summary>A replay boundary was set in <paramref name="turn"/>; the recording of the conversation must follow.</summary>
    public void MigrationBegan(TurnId turn) => _migrations.Add(turn);

    /// <summary>A prompt or an answer was produced in <paramref name="turn"/>; its recording must follow.</summary>
    public void MessageProduced(TurnId turn) => _produced.Add(turn);

    /// <summary>Messages were recorded in <paramref name="turn"/>.</summary>
    public void MessagesRecorded(TurnId turn)
    {
        _migrations.Remove(turn);
        _produced.Remove(turn);
    }

    /// <summary>Fails the batch when a consumption was left without its action.</summary>
    public void RequireDischarged()
    {
        if (_tickets.Count > 0)
        {
            throw Reject.Precondition("A ticket was consumed without an op.started for its operation in the same batch.");
        }

        if (_approvals.Count > 0)
        {
            throw Reject.Precondition("An approval was consumed without an op.authorized for its operation in the same batch.");
        }

        if (_controls.Count > 0 || _decisions.Count > 0)
        {
            throw Reject.Precondition("A host-control approval was consumed without the change it pays for in the same batch.");
        }

        if (_contexts.Count > 0)
        {
            throw Reject.Precondition("A context was reduced or rebased without the context.compiled of its request in the same batch.");
        }

        if (_migrations.Count > 0)
        {
            throw Reject.Precondition("A replay boundary was set without the recording of the conversation in the same batch.");
        }

        if (_produced.Count > 0)
        {
            throw Reject.Precondition("A turn started or a model answered without the recording of its message in the same batch.");
        }

        if (_stalls.Count > 0)
        {
            throw Reject.Precondition($"A goal reached a stall condition ({string.Join(", ", _stalls.Values)}) without its goal.stalled in the same batch.");
        }
    }
}
