using Ag1.Contracts.Events;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// The way out of a rigorous check that keeps failing (2026-12-10): once one strength or review verifier has failed on <see cref="Failures"/>
/// different revisions of the work (each receipt's revision before its run; 2026-12-11), since the goal's start or the owner's last return, a completion may cite that verifier's latest
/// receipt although it failed, and then the goal goes to the owner's review with <see cref="ReviewReason.ReviewFindings"/> or
/// <see cref="ReviewReason.TestStrengthBelowBar"/>, never to its completion. Never for a build or a test. Derived from the receipts and the
/// session's stream alone: each receipt's seq and revision before its run, against the seq of the goal's start or of its last <c>goal.review_returned</c>.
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
    /// kind's, the latest of its verifier in the goal, after at least <see cref="Failures"/> failures of that verifier since the goal started
    /// or the owner last returned it.
    /// </summary>
    public static bool Admits(ReceiptRow receipt, GoalRow goal, in EventContext context, JournalTables tables)
    {
        if (receipt.Status == VerificationStatus.Passed || !IsRigorous(receipt.Kind) || receipt.GoalId != goal.GoalId)
        {
            return false;
        }

        List<ReceiptRow> ofVerifier = [.. tables.Receipts.ListGoal(goal.GoalId).Where(row => string.Equals(row.VerifierId, receipt.VerifierId, StringComparison.Ordinal))];
        if (ofVerifier.Count == 0 || ofVerifier[^1].ReceiptId != receipt.ReceiptId)
        {
            return false;
        }

        long since = Math.Max(goal.StartedSeq.Value, tables.Streams.LastOfType(StreamId.ForSession(goal.SessionId), EventTypes.GoalReviewReturned, context.Seq.Value));
        // Each revision of the work it judged counts once (2026-12-11): a run on unchanged work is no new attempt.
        return ofVerifier.Where(row => row.Status != VerificationStatus.Passed && row.RecordedSeq.Value > since)
            .Select(static row => row.SourceRevisionBefore).Distinct().Count() >= Failures;
    }
}
