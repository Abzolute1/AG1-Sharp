using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Recovery;

/// <summary>The ordered actions recovery will append, with their counts.</summary>
/// <param name="Actions">Grouped by session; within a session: tickets, approvals, operations, open turns, then the session itself.</param>
/// <param name="Counts">How many of each kind, reported in <c>journal.recovery_completed</c>.</param>
public sealed record RecoveryPlan(IReadOnlyList<RecoveryAction> Actions, RecoveryCounts Counts)
{
    /// <summary>
    /// The host-control approvals to void, ordered by stream and then by id; each is voided on its own stream, and
    /// counted with the other approvals in <see cref="RecoveryCounts.ApprovalsVoided"/>.
    /// </summary>
    public IReadOnlyList<ControlVoid> ControlVoids { get; init; } = [];

    /// <summary>A requested or granted host-control approval is voided on <paramref name="Stream"/>.</summary>
    /// <param name="Stream">The policy stream or a workspace stream.</param>
    /// <param name="ApprovalId">The approval.</param>
    public sealed record ControlVoid(StreamId Stream, ApprovalId ApprovalId);
}
