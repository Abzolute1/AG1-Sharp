using Ag1.Domain.Authority;
using Ag1.Domain.Ids;

namespace Ag1.Domain.Ports;

/// <summary>
/// Shows an action to the person who owns the session and brings back their answer (design spec §7.10).
/// </summary>
public interface IApprovalPresenter
{
    /// <summary>Whether someone is there to answer. Without a presenter every action that would ask is denied (fixed rule F-7).</summary>
    bool IsAttached { get; }

    /// <summary>
    /// Shows <paramref name="view"/> and waits for the answer. Cancelling withdraws the question; a presenter
    /// that goes away answers with a denial.
    /// </summary>
    ValueTask<ApprovalAnswer> PresentAsync(ApprovalView view, CancellationToken cancellationToken);

    /// <summary>
    /// Says why the question about to be withdrawn is withdrawn (revision 19, S-P3-24): <c>expired</c> or
    /// <c>policyChanged</c>; a question withdrawn without it was cancelled.
    /// </summary>
    void Withdrawing(ApprovalId approvalId, string reason)
    {
    }
}
