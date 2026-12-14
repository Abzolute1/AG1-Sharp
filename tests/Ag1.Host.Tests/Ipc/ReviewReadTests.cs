using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>review.read</c> (plan revision 84, design notes C29): what waits for the owner's review of a goal, from the
/// session's stream and the summary's blob, in the words of the Host's question; read-only and open to <c>automation</c>.
/// </summary>
public sealed class ReviewReadTests
{
    [Fact]
    public async Task A_goal_in_review_is_read_with_its_reasons_and_the_models_account_and_a_goal_at_work_reads_as_not_waiting()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        WorkspaceId workspace = (await bench.Grants.ListAsync(TestContext.Current.CancellationToken))[0].WorkspaceId;
        SessionInfoBody session = await owner.CreateSessionAsync(workspace, HostBench.Script(ModelScript.Call(("c1", "complete", """{"summary":"Tidied.","evidence":[]}""")), ModelScript.Say("Waiting.")));
        SessionInfoBody quiet = await owner.CreateSessionAsync(workspace, HostBench.Script(ModelScript.Say("Working on it.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes"));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(quiet.SessionId, "Sort the notes"));

        ReviewBody review = await automation.CallAsync<ReviewReadBody, ReviewBody>(UiMethods.ReviewRead, new ReviewReadBody(session.SessionId));
        ReviewBody none = await automation.CallAsync<ReviewReadBody, ReviewBody>(UiMethods.ReviewRead, new ReviewReadBody(quiet.SessionId));

        Assert.Equal((true, "Tidy the notes", "Tidied."), (review.Waiting, review.Objective, review.Summary));
        Assert.Equal(["no verifier: nothing checked the work"], review.Reasons!);
        Assert.Equal(["none pinned: nothing checked the work"], review.Verifiers!);
        Assert.StartsWith("sha256:", review.SourceRevision, StringComparison.Ordinal);
        Assert.Equal((false, null, null), (none.Waiting, none.Reasons, none.Summary));

        // Returned to the work, the goal keeps its review event and no longer waits.
        await owner.CallAsync<GoalReviewBody, GoalReviewResultBody>(UiMethods.GoalReview, new GoalReviewBody(session.SessionId, GoalReviewDecisions.Return));
        Assert.False((await automation.CallAsync<ReviewReadBody, ReviewBody>(UiMethods.ReviewRead, new ReviewReadBody(session.SessionId))).Waiting);
        Assert.Equal("AG1-JRN-016", (await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<ReviewReadBody, ReviewBody>(UiMethods.ReviewRead, new ReviewReadBody(SessionId.Parse("ses_0000000000000000000000000000dead"))))).Code);
    }

    [Fact]
    public void Each_verifiers_latest_receipt_is_named_and_the_paths_and_the_summary_are_bounded()
    {
        var ids = new SequentialIdSource();
        GoalId goal = GoalId.New(ids);
        Sha256Digest digest = Sha256Digest.Compute("x"u8);
        var started = new GoalStarted(goal, "Ship it", [], GoalMode.Direct, false, new GoalBudgets(1, 1, 1, 1), digest,
            [new PinnedVerifier("dotnet.test", "dotnet", VerifierKind.Test, digest), new PinnedVerifier("dotnet.build", "dotnet", VerifierKind.Build, digest)], digest, digest);
        VerificationId first = VerificationId.New(ids);
        VerificationId latest = VerificationId.New(ids);
        VerificationRecorded Receipt(VerificationId id, VerificationStatus status) =>
            new(id, OperationId.New(ids), "dotnet.test", VerifierKind.Test, digest, digest, 0, status, digest, digest, ArtifactId.New(ids), false, [], goal);
        var review = new GoalReviewRequired(goal, [ReviewReason.SourceDrift, ReviewReason.VerifierInputsModified], [], digest, [.. Enumerable.Range(0, ReviewLimits.MaxPaths + 4).Select(static index => $"tests/t{index}.cs")]);

        ReviewBody body = ReviewReader.Of(started, review, [Receipt(first, VerificationStatus.Failed), Receipt(latest, VerificationStatus.Passed)], new string('s', ReviewLimits.MaxSummaryLength + 10));

        Assert.Equal([$"dotnet.test: passed ({TypedId.Format(latest)})", "dotnet.build: never run"], body.Verifiers!);
        Assert.Equal(["the sources changed during or after the checks it cites", "tests or other files the verifiers rely on were added, changed or removed during the goal (the changed paths list them), so its passing checks may rest on tests the model wrote"], body.Reasons!);
        Assert.Equal((ReviewLimits.MaxPaths, 4, ReviewLimits.MaxSummaryLength), (body.ChangedPaths!.Count, body.MorePaths, body.Summary!.Length));
        Assert.Null(ReviewReader.Of(started, review, [], null).Summary);
    }

    [Fact]
    public void A_rigorous_check_that_did_not_pass_is_shown_with_what_it_found_under_its_line()
    {
        var ids = new SequentialIdSource();
        GoalId goal = GoalId.New(ids);
        Sha256Digest digest = Sha256Digest.Compute("x"u8);
        var started = new GoalStarted(goal, "Make add correct", [], GoalMode.Direct, false, new GoalBudgets(1, 1, 1, 1), digest,
            [new PinnedVerifier("node.strength", "node", VerifierKind.Strength, digest)], digest, digest, Rigorous: true);
        var strength = new VerificationRecorded(
            VerificationId.New(ids), OperationId.New(ids), "node.strength", VerifierKind.Strength, digest, digest, 1, VerificationStatus.Failed, digest, digest, ArtifactId.New(ids), false, [], goal,
            Strength: new StrengthResults(19, 20, 20, [new StrengthSurvivor("src/calc.js", 1, "a + b", "a - b")]));
        var review = new GoalReviewRequired(goal, [ReviewReason.TestStrengthBelowBar], [strength.ReceiptId], digest, []);

        ReviewBody body = ReviewReader.Of(started, review, [strength], null, new Dictionary<VerificationId, string> { [strength.ReceiptId] = Kernel.Goals.RigorousFindings.Of(strength, []) });

        Assert.Equal([$"node.strength: failed ({TypedId.Format(strength.ReceiptId)})\n  the tests caught 19 of 20 changes; not noticed:\n  src/calc.js:1: a + b  ->  a - b"], body.Verifiers!);
        Assert.StartsWith("the strength check failed three times or more", Assert.Single(body.Reasons!), StringComparison.Ordinal);
    }
}
