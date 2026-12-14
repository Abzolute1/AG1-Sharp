using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;
using Ag1.Kernel.Goals;

namespace Ag1.Host.Events;

/// <summary>
/// Answers <c>review.read</c> (plan revision 84, design notes C29) from the session's stream and the blob its
/// review names, as the owner's question about the review is built (P4's <c>GoalReviews</c>), and with its words
/// (<see cref="ReviewWords"/>). It writes nothing, and decides nothing.
/// </summary>
internal sealed class ReviewReader(JournalReader reader, IBlobStore blobs)
{
    private static readonly string[] Types = [EventTypes.GoalStarted, EventTypes.GoalReviewRequired, EventTypes.VerifyRecorded];

    /// <summary>What waits for the owner's review of the session's goal; <c>waiting: false</c> when nothing does.</summary>
    /// <exception cref="Ag1Exception">The session does not exist.</exception>
    public async Task<ReviewBody> ReadAsync(ReviewReadBody read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (await reader.FindSessionAsync(read.SessionId, cancellationToken).ConfigureAwait(false) is null)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {read.SessionId} does not exist.");
        }

        if (await reader.FindActiveGoalAsync(read.SessionId, cancellationToken).ConfigureAwait(false) is not { Phase: GoalPhase.ReviewRequired } goal)
        {
            return new ReviewBody(Waiting: false);
        }

        (GoalStarted? started, GoalReviewRequired? review, List<VerificationRecorded> receipts) = await GatherAsync(read.SessionId, goal.GoalId, cancellationToken).ConfigureAwait(false);
        if (started is null || review is null)
        {
            return new ReviewBody(Waiting: false);
        }

        var found = new Dictionary<VerificationId, string>();
        foreach (VerificationRecorded latest in started.Verifiers
            .Select(pinned => receipts.LastOrDefault(receipt => string.Equals(receipt.VerifierId, pinned.VerifierId, StringComparison.Ordinal)))
            .OfType<VerificationRecorded>()
            .Where(static receipt => receipt.Status != VerificationStatus.Passed && (receipt.Strength is not null || receipt.Review is not null)))
        {
            // What a rigorous check found, under its line (2026-12-10): a review's findings from the verdict its receipt's output keeps.
            byte[] verdict = latest.Review is not null && await reader.FindArtifactAsync(latest.OutputArtifact, cancellationToken).ConfigureAwait(false) is { } artifact
                ? Encoding.UTF8.GetBytes(await ReadTextAsync(artifact.Sha256, cancellationToken).ConfigureAwait(false))
                : [];
            found[latest.ReceiptId] = RigorousFindings.Of(latest, verdict);
        }

        return Of(started, review, receipts, review.Summary is { } digest ? await ReadTextAsync(digest, cancellationToken).ConfigureAwait(false) : null, found);
    }

    /// <summary>The body of a review, from its events; every text from the model cut.</summary>
    internal static ReviewBody Of(GoalStarted started, GoalReviewRequired review, IReadOnlyList<VerificationRecorded> receipts, string? summary, IReadOnlyDictionary<VerificationId, string>? found = null) => new(
        Waiting: true,
        TaskReader.Cut(started.Objective),
        [.. review.Reasons.Select(ReviewWords.Explain)],
        started.Verifiers.Count == 0
            ? ["none pinned: nothing checked the work"]
            : [.. started.Verifiers.Select(pinned => receipts.LastOrDefault(receipt => string.Equals(receipt.VerifierId, pinned.VerifierId, StringComparison.Ordinal)) is { } latest
                ? $"{pinned.VerifierId}: {ReviewWords.Status(latest.Status)} ({TypedId.Format(latest.ReceiptId)})"
                    + (found?.GetValueOrDefault(latest.ReceiptId) is { Length: > 0 } lines ? "\n" + lines : string.Empty)
                : $"{pinned.VerifierId}: never run")],
        review.SourceRevision.ToString(),
        [.. review.ChangedPaths.Take(ReviewLimits.MaxPaths).Select(TaskReader.Cut)],
        Math.Max(0, review.ChangedPaths.Count - ReviewLimits.MaxPaths),
        summary is null ? null : Cut(summary));

    private static string Cut(string text) =>
        text.Length <= ReviewLimits.MaxSummaryLength ? text : text[..(char.IsHighSurrogate(text[ReviewLimits.MaxSummaryLength - 1]) ? ReviewLimits.MaxSummaryLength - 1 : ReviewLimits.MaxSummaryLength)];

    private async Task<(GoalStarted? Started, GoalReviewRequired? Review, List<VerificationRecorded> Receipts)> GatherAsync(SessionId session, GoalId goal, CancellationToken cancellationToken)
    {
        GoalStarted? started = null;
        GoalReviewRequired? review = null;
        var receipts = new List<VerificationRecorded>();
        // Only the goal's start, its review and its receipts are read, filtered by the journal (audit 2026-12-02, J3).
        foreach (JournalEvent stored in await StreamOfTypes.ReadAsync(reader, StreamId.ForSession(session), Types, cancellationToken).ConfigureAwait(false))
        {
            switch (EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span))
            {
                case GoalStarted one when one.GoalId == goal:
                    started = one;
                    break;
                case GoalReviewRequired one when one.GoalId == goal:
                    review = one;
                    break;
                case VerificationRecorded one when one.GoalId == goal:
                    receipts.Add(one);
                    break;
            }
        }

        return (started, review, receipts);
    }

    private async Task<string> ReadTextAsync(Sha256Digest digest, CancellationToken cancellationToken)
    {
        Stream content = await blobs.OpenReadAsync(digest, cancellationToken).ConfigureAwait(false);
        await using (content.ConfigureAwait(false))
        {
            using var text = new StreamReader(content, Encoding.UTF8);
            return await text.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
