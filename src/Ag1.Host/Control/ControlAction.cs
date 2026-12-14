using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Host.Control;

/// <summary>A host-control action as the owner is asked about it (P3.5 batch 3, S-P3-28).</summary>
/// <param name="Subject"><c>workspace.grant</c>, <c>workspace.revoke</c> or <c>policy.set</c>.</param>
/// <param name="Stream">The stream the action changes, where its approval is journaled.</param>
/// <param name="ActionDigest">The digest that binds what is shown (<see cref="ControlDigests"/>).</param>
/// <param name="PolicyRevision">The policy in force when it is asked.</param>
/// <param name="Fields">What the owner is shown, in view order.</param>
/// <param name="Session">
/// The session the action belongs to, when it is one of a session's (<c>verifier.activate</c>, plan revision 45, R12): its
/// question names that session, so that the client attending the session shows it among the session's own.
/// </param>
internal sealed record ControlAction(string Subject, StreamId Stream, Sha256Digest ActionDigest, PolicyRevision PolicyRevision, IReadOnlyList<ApprovalField> Fields, SessionId? Session = null);
