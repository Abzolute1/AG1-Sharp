using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Journal.Rows;

/// <summary>
/// One row of the <c>approvals</c> projection. An operation's approval names its operation; a host-control
/// approval (journal schema 5) names none, and carries its subject and the stream it is journaled on instead.
/// </summary>
public sealed record ApprovalRow(
    ApprovalId ApprovalId,
    OperationId? OperationId,
    ApprovalState State,
    Sha256Digest ActionDigest,
    long WorkspaceMutationSeq,
    PolicyRevision PolicyRevision,
    DateTimeOffset RequestedUtc,
    DateTimeOffset RequestExpiresUtc,
    DateTimeOffset? GrantedUtc,
    DateTimeOffset? GrantExpiresUtc,
    Epoch Epoch,
    Seq LastSeq)
{
    /// <summary>What the approval asks about: one of <see cref="ApprovalSubjects"/>.</summary>
    public string Subject { get; init; } = ApprovalSubjects.Operation;

    /// <summary>The stream of a host-control approval; null for an operation's, whose stream is its session's.</summary>
    public StreamId? Stream { get; init; }
}
