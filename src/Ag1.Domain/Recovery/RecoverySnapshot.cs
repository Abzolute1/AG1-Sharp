using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Domain.Recovery;

/// <summary>
/// What the journal's projections contained when a new writer opened. The input of <see cref="RecoveryPlanner"/>.
/// </summary>
/// <param name="NewEpoch">The epoch being opened.</param>
/// <param name="Sessions">Every session that is not closed.</param>
/// <param name="Operations">Every operation that is not terminal.</param>
/// <param name="Approvals">Every approval that is requested or granted.</param>
/// <param name="Tickets">Every ticket that is neither consumed nor voided.</param>
public sealed record RecoverySnapshot(
    Epoch NewEpoch,
    IReadOnlyList<RecoverySnapshot.Session> Sessions,
    IReadOnlyList<RecoverySnapshot.Operation> Operations,
    IReadOnlyList<RecoverySnapshot.Approval> Approvals,
    IReadOnlyList<RecoverySnapshot.Ticket> Tickets)
{
    /// <summary>Every turn that has not ended. A turn left open by an earlier writer can never continue.</summary>
    public IReadOnlyList<Turn> Turns { get; init; } = [];

    /// <summary>Every host-control approval that is requested or granted (journal schema 5).</summary>
    public IReadOnlyList<ControlApproval> ControlApprovals { get; init; } = [];

    /// <summary>Every background job in <c>Intent</c> or <c>Running</c> (journal schema 6, P4.4 contract 15).</summary>
    public IReadOnlyList<Job> Jobs { get; init; } = [];

    /// <summary>Every reservation of a goal's budget that is still <c>Reserved</c> (journal schema 6, P4.4 contract 11).</summary>
    public IReadOnlyList<Reservation> Reservations { get; init; } = [];

    /// <summary>Every goal that executes or verifies, so can stall, in a session that is not closed (journal schema 6).</summary>
    public IReadOnlyList<StallableGoal> Goals { get; init; } = [];

    /// <summary>Every child running or checkpointed, with the epoch it last ran in (journal schema 6).</summary>
    public IReadOnlyList<Child> Subagents { get; init; } = [];

    /// <summary>Every compaction still reserved (journal schema 6).</summary>
    public IReadOnlyList<Compaction> Compactions { get; init; } = [];

    /// <summary>A running child, on its parent's stream.</summary>
    public sealed record Child(SubagentId Id, SessionId ParentSessionId, Epoch Epoch);

    /// <summary>A reserved compaction.</summary>
    public sealed record Compaction(CompactionId Id, SessionId SessionId);

    /// <summary>A reservation never settled: a model request's, or, when <paramref name="ModelRequest"/> is false, a tool call's.</summary>
    /// <param name="Id">The reservation.</param>
    /// <param name="SessionId">Its goal's session.</param>
    /// <param name="GoalId">Its goal.</param>
    /// <param name="ModelRequest">Whether it is a model request's, whose usage only the provider could have reported.</param>
    public sealed record Reservation(ReservationId Id, SessionId SessionId, GoalId GoalId, bool ModelRequest = true);

    /// <summary>A goal that can stall: how many of its reservations are unresolved, and whether its spend has reached a limit.</summary>
    public sealed record StallableGoal(GoalId Id, SessionId SessionId, int Unresolved, bool Exhausted);

    /// <summary>A live job and the epoch of its intent.</summary>
    public sealed record Job(JobId Id, SessionId SessionId, Epoch Epoch);

    /// <summary>A session row.</summary>
    public sealed record Session(SessionId Id, SessionState State);

    /// <summary>A turn row.</summary>
    public sealed record Turn(TurnId Id, SessionId SessionId);

    /// <summary>An operation row.</summary>
    public sealed record Operation(OperationId Id, SessionId SessionId, OperationState State, Epoch EpochCreated);

    /// <summary>An approval row.</summary>
    public sealed record Approval(ApprovalId Id, SessionId SessionId, ApprovalState State);

    /// <summary>A host-control approval row, journaled on the stream its action changes.</summary>
    public sealed record ControlApproval(ApprovalId Id, StreamId Stream, ApprovalState State);

    /// <summary>A ticket row.</summary>
    public sealed record Ticket(TicketId Id, SessionId SessionId);
}
