using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The review receipt and the way out of a rigorous check that keeps failing, in the journal (2026-12-10, schema 15): a review receipt, and
/// no other, carries well formed counts, kept in its row, and passes exactly when they are a pass; only a rigorous goal pins a review, as
/// the verifier <c>review</c>; from the third failure of one strength or review verifier since the goal's start or the owner's last return,
/// a completion may cite its latest failed receipt, and then the goal goes to the owner with the reason of its kind, never to completion.
/// </summary>
public sealed class ReviewProjectionTests : GoalJournalTest
{
    private static readonly PinnedVerifier NodeTest = new("node.test", "node", VerifierKind.Test, Sha256Digest.Compute("node test"u8));
    private static readonly PinnedVerifier NodeStrength = new("node.strength", "node", VerifierKind.Strength, Sha256Digest.Compute("node strength"u8));
    private static readonly PinnedVerifier Review = new("review", "review", VerifierKind.Review, Sha256Digest.Compute("review"u8));
    private static readonly ReviewResults Pass = new(0, 6, 1, 2, 14);
    private static readonly ReviewResults Findings = new(2, 4, 0, 1, 9, "2 findings of the review stand.");
    private static readonly StrengthResults Weak = new(10, 20, 31, [.. Enumerable.Range(1, 10).Select(static line => new StrengthSurvivor("src/a.js", line, "x < y", "x >= y"))]);

    [Fact]
    public async Task A_rigorous_goal_completes_on_a_passed_review_receipt_whose_counts_its_row_keeps()
    {
        GoalId goal = await StartRigorousAsync();
        VerificationId test = await ReceiptOfAsync(goal, NodeTest, VerificationStatus.Passed);
        VerificationId review = await ReceiptOfAsync(goal, Review, VerificationStatus.Passed, review: Pass);
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test], Config, []));
        await Session.AppendAsync(new GoalCompleted(goal, Revision, [test, review], Config, []));

        Assert.Equal(GoalPhase.Completed, (await GoalAsync(goal)).Phase);
        await using (JournalReader reader = Journal.OpenReader())
        {
            ReceiptRow row = Assert.Single(await reader.ListReceiptsAsync(Session.SessionId, Ct), candidate => candidate.ReceiptId == review);
            Assert.Equal((VerifierKind.Review, Pass, (StrengthResults?)null), (row.Kind, row.Review, row.Strength));
        }

        await ReopenAsync();
        JournalAssert.Valid(Journal);
    }

    [Theory]
    [InlineData("a review receipt without counts")]
    [InlineData("a test receipt with review counts")]
    [InlineData("a passed review with a finding")]
    [InlineData("a passed review with too few checked")]
    [InlineData("a passed review with a reason")]
    [InlineData("a failed review that is a pass")]
    [InlineData("a failed review without a reason")]
    [InlineData("a review that timed out")]
    [InlineData("counts past their limits")]
    public async Task A_review_receipt_that_is_not_well_formed_is_refused(string variant)
    {
        GoalId goal = await StartRigorousAsync();
        (PinnedVerifier pinned, VerificationStatus status, ReviewResults? results) = variant switch
        {
            "a review receipt without counts" => (Review, VerificationStatus.Failed, (ReviewResults?)null),
            "a test receipt with review counts" => (NodeTest, VerificationStatus.Passed, Pass),
            "a passed review with a finding" => (Review, VerificationStatus.Passed, Pass with { Findings = 1 }),
            "a passed review with too few checked" => (Review, VerificationStatus.Passed, Pass with { Checked = 4 }),
            "a passed review with a reason" => (Review, VerificationStatus.Passed, Pass with { Reason = "It ended." }),
            "a failed review that is a pass" => (Review, VerificationStatus.Failed, Pass),
            "a failed review without a reason" => (Review, VerificationStatus.Failed, Findings with { Reason = null }),
            "a review that timed out" => (Review, VerificationStatus.TimedOut, Findings),
            _ => (Review, VerificationStatus.Failed, Findings with { Requests = ReviewResults.MostRequests + 1 }),
        };
        ArtifactId output = await ArtifactAsync();
        OperationId check = await Session.StartNewOperationAsync("check");

        await RejectedAsync(ErrorCodes.PayloadInvalid, new OpSucceeded(check, Text, EffectCertainty.Committed), Recorded(goal, check, output, pinned, status, null, results));
    }

    [Theory]
    [InlineData(null, "review")]
    [InlineData(true, "reviewer")]
    public async Task Only_a_rigorous_goal_pins_a_review_and_only_as_the_verifier_review(bool? rigorous, string id)
    {
        GoalStarted started = await StartedAsync(verifiers: [NodeTest, Review with { VerifierId = id }]);

        await RejectedAsync(ErrorCodes.PayloadInvalid, started with { Rigorous = rigorous });
    }

    [Fact]
    public async Task From_the_third_failed_review_a_completion_citing_the_latest_goes_to_the_owner_with_the_findings_as_its_reason()
    {
        GoalId goal = await StartRigorousAsync();
        VerificationId test = await ReceiptOfAsync(goal, NodeTest, VerificationStatus.Passed);
        VerificationId first = await ReceiptOfAsync(goal, Review, VerificationStatus.Failed, review: Findings, at: Work(1));
        VerificationId second = await ReceiptOfAsync(goal, Review, VerificationStatus.Failed, review: Findings, at: Work(2));
        await CommittingAsync(goal);

        // Two failures: the failed receipt does not stand, as before.
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.SourceDrift, ReviewReason.ReviewFindings], [test, second], Revision, []));
        await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.VerifierUnmet));
        VerificationId third = await ReceiptOfAsync(goal, Review, VerificationStatus.Failed, review: Findings);
        await CommittingAsync(goal);

        // The third: only the latest stands, only for the owner, and only with the reason that says so.
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test, third], Config, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.SourceDrift, ReviewReason.ReviewFindings], [test, first], Revision, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.SourceDrift], [test, third], Revision, []));
        await Session.AppendAsync(new GoalReviewRequired(goal, [ReviewReason.ReviewFindings], [test, third], Revision, []));

        Assert.Equal(GoalPhase.ReviewRequired, (await GoalAsync(goal)).Phase);
        await ReopenAsync();
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_strength_check_that_keeps_failing_goes_to_the_owner_below_the_bar_and_a_failing_test_never_does()
    {
        GoalId goal = await StartRigorousAsync(NodeTest, NodeStrength);
        VerificationId test = default;
        VerificationId strength = default;
        for (int run = 2; run >= 0; run--)
        {
            test = await ReceiptOfAsync(goal, NodeTest, VerificationStatus.Failed, at: Work(run));
            strength = await ReceiptOfAsync(goal, NodeStrength, VerificationStatus.Failed, strength: Weak, at: Work(run));
        }

        VerificationId passedTest = await ReceiptOfAsync(goal, NodeTest, VerificationStatus.Passed);
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.TestStrengthBelowBar], [test, strength], Revision, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.ReviewFindings], [passedTest, strength], Revision, []));
        await Session.AppendAsync(new GoalReviewRequired(goal, [ReviewReason.TestStrengthBelowBar], [passedTest, strength], Revision, []));

        Assert.Equal(GoalPhase.ReviewRequired, (await GoalAsync(goal)).Phase);
    }

    [Fact]
    public async Task The_owners_return_starts_the_count_again()
    {
        GoalId goal = await StartRigorousAsync();
        VerificationId test = await ReceiptOfAsync(goal, NodeTest, VerificationStatus.Passed);
        VerificationId latest = default;
        for (int run = 2; run >= 0; run--)
        {
            latest = await ReceiptOfAsync(goal, Review, VerificationStatus.Failed, review: Findings, at: Work(run));
        }

        await CommittingAsync(goal);
        var review = new GoalReviewRequired(goal, [ReviewReason.ReviewFindings], [test, latest], Revision, []);
        await Session.AppendAsync(review);
        Sha256Digest answer = OwnerDecisionDigest.Review(goal, accept: false, Sha256Digest.Compute(EventRegistry.Encode(review)));
        ApprovalId approval = ApprovalId.New(Journal.Ids);
        await Session.AppendAsync(new ApprovalControlRequested(approval, ApprovalSubjects.GoalReview, answer, PolicyDocument.Default.Revision), new ApprovalGranted(approval));
        await Session.AppendAsync(new ApprovalControlConsumed(approval, answer), new GoalReviewReturned(goal));

        // After the return, the same receipt and two new failures do not stand; the third failure since the return does, on work that failed
        // before the return too: the count starts again.
        await CommittingAsync(goal);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.ReviewFindings], [test, latest], Revision, []));
        await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.VerifierUnmet));
        for (int run = 3; run <= 4; run++)
        {
            latest = await ReceiptOfAsync(goal, Review, VerificationStatus.Failed, review: Findings, at: Work(run));
        }

        await CommittingAsync(goal);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.SourceDrift, ReviewReason.ReviewFindings], [test, latest], Revision, []));
        await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.VerifierUnmet));
        latest = await ReceiptOfAsync(goal, Review, VerificationStatus.Failed, review: Findings);
        await CommittingAsync(goal);
        await Session.AppendAsync(new GoalReviewRequired(goal, [ReviewReason.ReviewFindings], [test, latest], Revision, []));

        Assert.Equal(GoalPhase.ReviewRequired, (await GoalAsync(goal)).Phase);
        await ReopenAsync();
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Three_failures_on_one_revision_of_the_work_are_one_attempt_and_do_not_reach_the_owner()
    {
        GoalId goal = await StartRigorousAsync();
        VerificationId test = await ReceiptOfAsync(goal, NodeTest, VerificationStatus.Passed);
        VerificationId latest = default;
        for (int run = 0; run < 3; run++)
        {
            latest = await ReceiptOfAsync(goal, Review, VerificationStatus.Failed, review: Findings);
        }

        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.ReviewFindings], [test, latest], Revision, []));
        await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.VerifierUnmet));
        Assert.Equal(GoalPhase.Executing, (await GoalAsync(goal)).Phase);
    }

    [Fact]
    public async Task A_failure_again_on_an_older_revision_after_a_newer_one_is_not_counted_twice()
    {
        GoalId goal = await StartRigorousAsync();
        VerificationId test = await ReceiptOfAsync(goal, NodeTest, VerificationStatus.Passed, at: Work(1));
        VerificationId latest = default;
        foreach (int run in (int[])[1, 2, 1])
        {
            latest = await ReceiptOfAsync(goal, Review, VerificationStatus.Failed, review: Findings, at: Work(run));
        }

        await CommittingAsync(goal);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.ReviewFindings], [test, latest], Work(1), []));
        await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.VerifierUnmet));

        // A third revision makes three; the latest, back on the first, then stands for the owner.
        await ReceiptOfAsync(goal, Review, VerificationStatus.Failed, review: Findings, at: Work(3));
        latest = await ReceiptOfAsync(goal, Review, VerificationStatus.Failed, review: Findings, at: Work(1));
        await CommittingAsync(goal);
        await Session.AppendAsync(new GoalReviewRequired(goal, [ReviewReason.ReviewFindings], [test, latest], Work(1), []));

        Assert.Equal(GoalPhase.ReviewRequired, (await GoalAsync(goal)).Phase);
    }

    /// <summary>A revision of the work: the goal's own for 0, another for each other number.</summary>
    private static Sha256Digest Work(int number) => number == 0 ? Revision : Sha256Digest.Compute(System.Text.Encoding.UTF8.GetBytes("work " + number.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    private async Task<GoalId> StartRigorousAsync(params PinnedVerifier[] verifiers)
    {
        GoalStarted started = await StartedAsync(verifiers: verifiers.Length == 0 ? [NodeTest, Review] : verifiers) with { Rigorous = true };
        await Session.AppendAsync(started);
        return started.GoalId;
    }

    private async Task<VerificationId> ReceiptOfAsync(GoalId goal, PinnedVerifier pinned, VerificationStatus status, StrengthResults? strength = null, ReviewResults? review = null, Sha256Digest? at = null)
    {
        ArtifactId output = await ArtifactAsync();
        OperationId check = await Session.StartNewOperationAsync("check");
        VerificationRecorded recorded = Recorded(goal, check, output, pinned, status, strength, review) with { SourceRevisionBefore = at ?? Revision, SourceRevisionAfter = at ?? Revision };
        await Session.AppendAsync(new OpSucceeded(check, Text, EffectCertainty.Committed), recorded);
        return recorded.ReceiptId;
    }

    private VerificationRecorded Recorded(GoalId goal, OperationId check, ArtifactId output, PinnedVerifier pinned, VerificationStatus status, StrengthResults? strength, ReviewResults? review) =>
        new(
            VerificationId.New(Journal.Ids), check, pinned.VerifierId, pinned.Kind, Config, Sha256Digest.Compute("argv"u8), status == VerificationStatus.Passed ? 0 : 1, status,
            Revision, Revision, output, Baseline: false, [], goal, Results: null, Strength: strength, Review: review);
}
