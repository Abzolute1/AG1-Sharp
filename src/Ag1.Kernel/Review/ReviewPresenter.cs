using Ag1.Domain.Authority;
using Ag1.Domain.Ports;

namespace Ag1.Kernel.Review;

/// <summary>
/// A reviewer's approver (2026-12-10): nobody. A review runs unattended, often at night, so a call of the reviewer's that the policy would
/// ask about is denied at once by fixed rule F-7, and the reviewer is told why, instead of the review waiting for an answer.
/// </summary>
internal sealed class ReviewPresenter : IApprovalPresenter
{
    /// <summary>The one there is.</summary>
    public static ReviewPresenter Nobody { get; } = new();

    private ReviewPresenter()
    {
    }

    public bool IsAttached => false;

    public ValueTask<ApprovalAnswer> PresentAsync(ApprovalView view, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(view);
        return ValueTask.FromResult(new ApprovalAnswer(view.ApprovalId, view.ActionDigest, ApprovalDecision.Deny));
    }
}
