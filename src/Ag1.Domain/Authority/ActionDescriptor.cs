using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Authority;

/// <summary>
/// The eight facts that make an action what it is (design spec §7.11). Their digest is what an approval and
/// a ticket bind to, so changing any of them requires new authority.
/// </summary>
/// <param name="Tool">The tool name.</param>
/// <param name="ArgsDigest">The digest of the tool name and the canonical arguments.</param>
/// <param name="Tier">The containment tier the action runs in.</param>
/// <param name="WorkspaceId">The workspace it acts on.</param>
/// <param name="WorkspaceMutationSeq">The session's workspace mutation counter.</param>
/// <param name="PolicyRevision">The policy in force.</param>
/// <param name="SessionId">The session it belongs to.</param>
/// <param name="OperationId">The operation that will perform it.</param>
public sealed record ActionDescriptor(
    string Tool,
    Sha256Digest ArgsDigest,
    ContainmentTier Tier,
    WorkspaceId WorkspaceId,
    long WorkspaceMutationSeq,
    PolicyRevision PolicyRevision,
    SessionId SessionId,
    OperationId OperationId)
{
    /// <summary>
    /// For a tool that starts a process, the digest of exactly what it starts (<see cref="Tools.CommandBinding"/>,
    /// plan revision 29); null for every other tool, whose action digest is the eight facts alone.
    /// </summary>
    public Sha256Digest? CommandDigest { get; init; }
}
