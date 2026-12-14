using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Ports;

/// <summary>
/// The owner's decisions a session needs while it runs (P4.4 contract 8; plan revision 45,
/// design notes G8): the Host asks them as host-control approvals of the owner attending the
/// session, journaled on the session's stream, and the Kernel spends what was granted in the batch of the change it
/// pays for (schema 6, D9).
/// </summary>
public interface IOwnerDecisions
{
    /// <summary>
    /// Whether an owner attends the session to be asked at all (2026-12-12): a goal whose workspace defines verifiers in
    /// <c>.ag1s/verify.json</c> does not start when nobody can be asked about them, rather than start without them unseen.
    /// </summary>
    bool Attended { get; }

    /// <summary>
    /// Asks the owner to activate the verifier <paramref name="verifierId"/> with the definition
    /// <paramref name="definitionDigest"/> for a goal's start (R12). Returns the granted approval to consume in the
    /// <c>goal.started</c> batch, or null when the owner denied it, it was not answered in time, or no owner attends the session.
    /// </summary>
    /// <exception cref="Errors.ToolException">A client with nobody at it denied it (2026-12-12): nobody decided, so the goal does not start.</exception>
    Task<ControlConsumption?> AskActivationAsync(
        SessionId sessionId,
        PolicyRevision policyRevision,
        string verifierId,
        Sha256Digest definitionDigest,
        IReadOnlyList<ApprovalField> fields,
        CancellationToken cancellationToken);
}
