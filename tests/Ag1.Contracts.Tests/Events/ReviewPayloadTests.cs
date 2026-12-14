using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Tests.Events;

/// <summary>
/// The review's members of the contracts (2026-12-10): <c>VerificationRecorded.review</c> is written only when present, so every payload
/// written before reads and writes as before; what a review's counts are when they pass, and when they are well formed.
/// </summary>
public sealed class ReviewPayloadTests
{
    private static readonly Sha256Digest Digest = Sha256Digest.Compute("x"u8);

    [Fact]
    public void A_receipt_without_counts_is_written_as_before_and_a_review_receipt_reads_back()
    {
        VerificationRecorded test = Receipt(VerifierKind.Test, null);
        VerificationRecorded review = Receipt(VerifierKind.Review, new ReviewResults(2, 4, 1, 3, 17, "2 findings of the review stand"));

        string plain = Encoding.UTF8.GetString(EventRegistry.Encode(test));
        string reviewed = Encoding.UTF8.GetString(EventRegistry.Encode(review));

        Assert.DoesNotContain("review", plain, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"kind\":\"Review\"", reviewed, StringComparison.Ordinal);
        Assert.Contains("\"review\":{\"checked\":4,\"dropped\":1,\"findings\":2,\"reason\":\"2 findings of the review stand\",\"requests\":17,\"verdictCalls\":3}", reviewed, StringComparison.Ordinal);
        Assert.Equal(review, EventRegistry.Decode(EventTypes.VerifyRecorded, 1, EventRegistry.Encode(review)));
        Assert.NotEqual(review, review with { Review = review.Review! with { Dropped = 0 } });
    }

    [Theory]
    [InlineData(0, 5, 1, null, true, true)]
    [InlineData(0, 4, 1, null, false, false)]
    [InlineData(0, 5, 0, null, false, false)]
    [InlineData(1, 5, 1, null, false, false)]
    [InlineData(0, 5, 1, "it ran out of its 20 minutes", false, true)]
    [InlineData(0, 0, 0, "the review ended without a verdict", false, true)]
    [InlineData(31, 0, 1, "many", false, false)]
    [InlineData(0, 41, 1, "many", false, false)]
    [InlineData(0, 0, 4, "many", false, false)]
    [InlineData(0, 0, 1, "", false, false)]
    public void A_review_passes_with_no_finding_five_checked_and_a_verdict_and_otherwise_carries_its_reason(int findings, int checkedEntries, int calls, string? reason, bool passes, bool wellFormed)
    {
        var results = new ReviewResults(findings, checkedEntries, 0, calls, 10, reason);

        Assert.Equal((passes, wellFormed), (results.Passes(), results.IsWellFormed()));
    }

    private static VerificationRecorded Receipt(VerifierKind kind, ReviewResults? review) =>
        new(
            VerificationId.FromValue(1), OperationId.FromValue(2), kind == VerifierKind.Review ? "review" : "node.test", kind, Digest, Digest, 1, VerificationStatus.Failed, Digest, Digest,
            ArtifactId.FromValue(3), false, [], GoalId.FromValue(4), Review: review);
}
