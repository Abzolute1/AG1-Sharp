using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The user's answer to a goal's review (P4.4 contract 10; plan revision 46, design notes
/// T3, R6): the question the owner is asked, built from the journal's records and never from the model's account, and
/// bound to the stored <c>goal.review_required</c> event (D9).
/// </summary>
internal static class GoalReviews
{
    /// <summary>The label of the model's summary: it is shown, and it is not evidence.</summary>
    public const string SummaryLabel = "The model's own account, not verified";

    /// <summary>The question of accepting (<paramref name="accept"/>) or returning the goal under review.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.GoalPhaseInvalid"/>: no goal of the session waits for a review.</exception>
    public static async Task<(GoalId Goal, OwnerQuestion Question)> QuestionAsync(SessionRecord record, KernelPorts ports, bool accept, CancellationToken cancellationToken)
    {
        GoalRecord goal = record.ActiveGoal switch
        {
            null => throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, $"Session {record.SessionId} has no goal to review."),
            { Phase: GoalPhase.ReviewRequired, Review: not null, ReviewSeq: > 0 } waiting => waiting,
            { } other => throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, $"Goal {other.Id} is {CognitionJson.Word(other.Phase)}; only a goal that waits for your review is accepted or returned."),
        };

        // The answer is bound to the review's own stored payload, which the journal recomputes (D9).
        GoalReviewRequired review = goal.Review!;
        IReadOnlyList<JournalEvent> stored = await ports.Reader.ReadAsync(new Seq(goal.ReviewSeq), 1, cancellationToken).ConfigureAwait(false);
        JournalEvent found = stored is [{ Type: EventTypes.GoalReviewRequired } one] && one.Seq.Value == goal.ReviewSeq
            ? one
            : throw new JournalException(ErrorCodes.ProjectionMismatch, $"The review of goal {goal.Id} is not event {goal.ReviewSeq}.");
        string summary = review.Summary is { } digest
            ? Encoding.UTF8.GetString(await ReceiptStore.ReadAsync(ports.Blobs, digest, cancellationToken).ConfigureAwait(false))
            : "(none)";
        var question = new OwnerQuestion(
            ApprovalSubjects.GoalReview,
            OwnerDecisionDigest.Review(goal.Id, accept, found.PayloadSha256),
            record.PolicyRevision,
            await FieldsAsync(record, ports.Blobs, goal, review, accept, summary, cancellationToken).ConfigureAwait(false));
        return (goal.Id, question);
    }

    /// <summary>
    /// What the owner is shown (T3): the decision, the goal, why it needs the review, each pinned verifier's latest
    /// receipt of the goal, with what a rigorous check that did not pass found under it, the source revision, the changed paths, and the
    /// model's summary labelled as its own.
    /// </summary>
    private static async Task<IReadOnlyList<ApprovalField>> FieldsAsync(SessionRecord record, IBlobStore blobs, GoalRecord goal, GoalReviewRequired review, bool accept, string summary, CancellationToken cancellationToken)
    {
        var verifiers = new List<string>();
        foreach (PinnedVerifier pinned in goal.Started.Verifiers)
        {
            verifiers.Add(await LatestAsync(record, blobs, goal, pinned.VerifierId, cancellationToken).ConfigureAwait(false));
        }

        return Fields(goal, review, accept, summary, verifiers);
    }

    private static IReadOnlyList<ApprovalField> Fields(GoalRecord goal, GoalReviewRequired review, bool accept, string summary, IReadOnlyList<string> verifiers) =>
    [
        new("Decision", accept ? "accept: the goal is completed" : "return: the goal goes back to the work, and the model continues it"),
        new("Goal", GoalText.Named(goal.Id, goal.Started)),
        new("Why it needs your review", string.Join("\n", review.Reasons.Select(ReviewWords.Explain))),
        new("Verifiers", goal.Started.Verifiers.Count == 0
            ? "none pinned: nothing checked the work"
            : string.Join("\n", verifiers)),
        new("Source revision", review.SourceRevision.ToString()),
        new("Changed paths", review.ChangedPaths.Count == 0 ? "none" : string.Join("\n", review.ChangedPaths)),
        new(SummaryLabel, summary),
    ];

    private static async Task<string> LatestAsync(SessionRecord record, IBlobStore blobs, GoalRecord goal, string verifier, CancellationToken cancellationToken)
    {
        if (record.Receipts.LastOrDefault(receipt => receipt.GoalId == goal.Id && string.Equals(receipt.VerifierId, verifier, StringComparison.Ordinal)) is not { } latest)
        {
            return $"{verifier}: never run";
        }

        string line = $"{verifier}: {ReviewWords.Status(latest.Status)} ({TypedId.Format(latest.ReceiptId)})";
        byte[] verdict = latest is { Review: not null, Status: not VerificationStatus.Passed } && record.Shelf.Artifact(latest.OutputArtifact) is { } artifact
            ? await ReceiptStore.ReadAsync(blobs, artifact.Sha256, cancellationToken).ConfigureAwait(false)
            : [];
        return RigorousFindings.Of(latest, verdict) is { Length: > 0 } found ? line + "\n" + found : line;
    }
}
