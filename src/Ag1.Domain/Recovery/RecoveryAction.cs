using Ag1.Domain.Ids;

namespace Ag1.Domain.Recovery;

/// <summary>
/// One thing recovery does. Every action makes something terminal; none grants, re-sends or re-mints anything
/// (design spec §7.2 rule 4).
/// </summary>
public abstract record RecoveryAction
{
    private RecoveryAction(SessionId sessionId) => SessionId = sessionId;

    /// <summary>The session whose stream receives the action's event.</summary>
    public SessionId SessionId { get; }

    /// <summary>An unconsumed ticket is voided.</summary>
    public sealed record VoidTicket(SessionId Session, TicketId TicketId) : RecoveryAction(Session);

    /// <summary>A requested or granted approval is voided.</summary>
    public sealed record VoidApproval(SessionId Session, ApprovalId ApprovalId) : RecoveryAction(Session);

    /// <summary>An operation that had not started is voided.</summary>
    public sealed record VoidOperation(SessionId Session, OperationId OperationId) : RecoveryAction(Session);

    /// <summary>An operation that had started is marked interrupted with an unknown effect.</summary>
    public sealed record InterruptOperation(SessionId Session, OperationId OperationId) : RecoveryAction(Session);

    /// <summary>A job left live by an earlier epoch is marked unknown; its process is never adopted or signalled (P4.4 contract 15).</summary>
    public sealed record MarkJobUnknown(SessionId Session, JobId JobId) : RecoveryAction(Session);

    /// <summary>A reservation never settled is unresolved and charged in full; nothing is refunded on uncertainty (P4.4 contract 11).</summary>
    public sealed record MarkBudgetUnresolved(SessionId Session, ReservationId ReservationId) : RecoveryAction(Session);

    /// <summary>
    /// A tool call's reservation, whose operation recovery interrupted, is settled at that outcome, charged as the call it was
    /// with its 0 tokens (plan revision 47: a tool call is "settled at its outcome"; plan revision 131, H10). Only a model request
    /// can have usage nobody reported.
    /// </summary>
    public sealed record SettleBudget(SessionId Session, ReservationId ReservationId) : RecoveryAction(Session);

    /// <summary>
    /// A goal that executes or verifies is stalled because what recovery left unresolved stops it: more than three
    /// unresolved reservations (<paramref name="UsageUnresolved"/>), or else a limit reached (P4.4 contract 11).
    /// </summary>
    public sealed record StallGoal(SessionId Session, GoalId GoalId, bool UsageUnresolved) : RecoveryAction(Session);

    /// <summary>A child that was running in an earlier epoch is suspended on its parent's stream; it runs again only as a new run (P4.4 contract 14).</summary>
    public sealed record SuspendSubagent(SessionId Session, SubagentId SubagentId) : RecoveryAction(Session);

    /// <summary>A compaction an earlier writer left reserved is abandoned, so the session can start turns again (P4.4 contract 13).</summary>
    public sealed record AbandonCompaction(SessionId Session, CompactionId CompactionId) : RecoveryAction(Session);

    /// <summary>A turn that was open is ended as interrupted.</summary>
    public sealed record EndTurn(SessionId Session, TurnId TurnId) : RecoveryAction(Session);

    /// <summary>An active session is suspended.</summary>
    public sealed record SuspendSession(SessionId Session) : RecoveryAction(Session);
}
