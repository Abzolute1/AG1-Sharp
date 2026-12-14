using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Host.Control;

namespace Ag1.Host.Sessions;

/// <summary>
/// The owner's decisions of one session (plan revision 45, design notes G8, R12, R13): asked as
/// host-control approvals of the owner connection that attends the session, on the session's stream, and returned
/// granted for the Kernel to spend in the batch of the change. Nobody attending, a denial, an expiry or a policy
/// change all leave the decision not taken.
/// </summary>
internal sealed class SessionOwnerDecisions : IOwnerDecisions
{
    private readonly HostControl _control;
    private readonly RemoteApprovalPresenter _presenter;

    public SessionOwnerDecisions(HostControl control, RemoteApprovalPresenter presenter)
    {
        _control = control;
        _presenter = presenter;
    }

    /// <inheritdoc />
    public bool Attended => _presenter.FirstOwner is not null;

    /// <inheritdoc />
    public async Task<ControlConsumption?> AskActivationAsync(
        SessionId sessionId,
        PolicyRevision policyRevision,
        string verifierId,
        Sha256Digest definitionDigest,
        IReadOnlyList<ApprovalField> fields,
        CancellationToken cancellationToken)
    {
        if (_presenter.FirstOwner is not { } owner)
        {
            return null;
        }

        var action = new ControlAction(ApprovalSubjects.VerifierActivate, StreamId.ForSession(sessionId), OwnerDecisionDigest.Activate(verifierId, definitionDigest), policyRevision, fields, sessionId);
        try
        {
            return await _control.AskAsync(owner, action, cancellationToken).ConfigureAwait(false);
        }
        catch (Ag1Exception unattended) when (unattended is not JournalException && string.Equals(unattended.Message, HostControl.NobodyAtTheClient, StringComparison.Ordinal))
        {
            // A client with nobody at it denied it: nobody decided, so the goal does not start without the owner's check (2026-12-12).
            throw new ToolException(
                ErrorCodes.VerifierFileInvalid,
                $"The goal did not start: .ag1s/verify.json defines {verifierId}, which runs only once the owner approves it, and the client attending this session has nobody at it to answer. Start the goal again where the owner can answer (the desktop app or an interactive terminal), or remove .ag1s/verify.json to start it without it.",
                unattended);
        }
        catch (Ag1Exception notTaken) when (notTaken is not JournalException)
        {
            // Denied, expired, voided by a policy change, or no longer an owner's: the verifier stays inactive (R13).
            return null;
        }
    }
}
