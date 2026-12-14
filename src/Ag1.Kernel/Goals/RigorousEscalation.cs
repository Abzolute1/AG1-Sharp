using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The way out of a rigorous check that keeps failing (2026-12-10), as the journal judges it: once one strength or review verifier has failed
/// on <see cref="Failures"/> different revisions of the work (each receipt's revision before its run; 2026-12-11), since the goal's start or
/// the owner's last return of it, a <c>complete</c> may cite that
/// verifier's latest receipt although it failed, and the goal then goes to the owner's review with <see cref="ReviewReason.ReviewFindings"/>
/// or <see cref="ReviewReason.TestStrengthBelowBar"/>, never to its completion. Never for a build or a test. The model is told both ways on
/// with the failure that opens this one; it is never told to stop fixing.
/// </summary>
internal static class RigorousEscalation
{
    /// <summary>The failed receipts of one rigorous verifier after which a completion may put its findings to the owner.</summary>
    public const int Failures = 3;

    /// <summary>Whether <paramref name="kind"/> is a rigorous kind, whose failures can be put to the owner.</summary>
    public static bool IsRigorous(VerifierKind kind) => kind is VerifierKind.Strength or VerifierKind.Review;

    /// <summary>The reason the owner reviews a goal whose completion cites a failed receipt of <paramref name="kind"/>.</summary>
    public static ReviewReason ReasonOf(VerifierKind kind) => kind == VerifierKind.Review ? ReviewReason.ReviewFindings : ReviewReason.TestStrengthBelowBar;

    /// <summary>
    /// Whether <paramref name="receipt"/>, which did not pass, may stand for its verifier in a completion of <paramref name="goal"/>: a rigorous
    /// kind's, the goal's latest of its verifier, after at least <see cref="Failures"/> failures of it since the start or the last return.
    /// </summary>
    public static bool Admits(GoalRecord goal, VerificationRecorded receipt) =>
        receipt.Status != VerificationStatus.Passed
        && IsRigorous(receipt.Kind)
        && receipt.GoalId == goal.Id
        && goal.LatestReceipt(receipt.VerifierId)?.ReceiptId == receipt.ReceiptId
        && goal.FailuresSinceReturn(receipt.VerifierId) >= Failures;

    /// <summary>
    /// What a failed rigorous receipt tells the model (2026-12-10; 2026-12-11): on work that already failed this verifier since the start or
    /// the last return, that it is no new attempt; with the third counted failure, its two ways on. Empty for any other receipt.
    /// </summary>
    public static string Options(GoalRecord? goal, VerificationRecorded receipt)
    {
        if (goal is null || receipt.Status == VerificationStatus.Passed || !IsRigorous(receipt.Kind) || receipt.GoalId != goal.Id)
        {
            return string.Empty;
        }

        if (goal.CountedFailure(receipt.VerifierId, receipt.SourceRevisionBefore) is { } earlier && earlier != receipt.ReceiptId)
        {
            return $"Nothing has changed since {TypedId.Format(earlier)}: this run is not a new attempt.\n";
        }

        if (!Admits(goal, receipt))
        {
            return string.Empty;
        }

        string what = receipt.Kind == VerifierKind.Review ? "the review's findings" : "the changes the tests did not notice";
        string call = goal.Started.Verifiers.FirstOrDefault(pinned => string.Equals(pinned.VerifierId, receipt.VerifierId, StringComparison.Ordinal)) is { } pinned
            ? GoalEvidence.CheckCall(pinned)
            : "check";
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{receipt.VerifierId} has now failed on {goal.FailuresSinceReturn(receipt.VerifierId)} different versions of the work since the goal started or the owner last returned it. "
            + $"You have two ways on: fix what it found and run {call} again; or call complete citing {TypedId.Format(receipt.ReceiptId)} with the goal's other current receipts, "
            + $"and the goal goes to the owner, who judges {what}.\n");
    }
}
