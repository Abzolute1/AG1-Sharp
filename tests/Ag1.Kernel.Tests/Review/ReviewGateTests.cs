using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Reviewing.ReviewGreet;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;
using static Ag1.Kernel.Tests.Support.ReviewBench;

namespace Ag1.Kernel.Tests.Reviewing;

/// <summary>
/// The review as a goal's verifier (2026-12-10): a rigorous goal pins it, as the verifier <c>review</c>, and its run records a receipt of
/// kind review that a completion cites; a goal that did not pin it, or whose other verifiers have no current pass, is refused with the
/// missing ones named; from the third failed review the model is told its two ways on, and a completion citing the latest goes to the
/// owner, who is shown the findings, and whose return starts the count again; a budget that runs out during a review is said plainly.
/// </summary>
public sealed class ReviewGateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_passed_review_records_a_receipt_of_its_kind_on_which_the_rigorous_goal_completes()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => RunGreet(),
            _ => RunShout(),
            _ => Call("read", """{"path":"lib/greet.js"}"""),
            _ => Verdict([], [.. EnoughChecked, ShoutChecked]),
            requests => Complete(Receipts(requests), "Reviewed and done."),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await CreateAsync(model);
        Work(bench, Module, "Hello, Ada!\n", "HELLO, ADA!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalStarted started = Assert.Single(events.OfType<GoalStarted>());
        Assert.Equal(("review", "review", VerifierKind.Review), Assert.Single(started.Verifiers) is var pinned ? (pinned.VerifierId, pinned.Profile, pinned.Kind) : default);
        VerificationRecorded receipt = Assert.Single(events.OfType<VerificationRecorded>());
        Assert.Equal(("review", VerifierKind.Review, VerificationStatus.Passed, 0), (receipt.VerifierId, receipt.Kind, receipt.Status, receipt.ExitCode));
        Assert.Equal((0, 6, 0, 1, (string?)null), (receipt.Review!.Findings, receipt.Review.Checked, receipt.Review.Dropped, receipt.Review.VerdictCalls, receipt.Review.Reason));
        Assert.Equal(Assert.Single(events.OfType<ArtifactRecorded>(), static artifact => artifact.Selector is "review").ArtifactId, receipt.OutputArtifact);
        Assert.Equal(receipt.SourceRevisionBefore, receipt.SourceRevisionAfter);
        Assert.StartsWith($"receipt {receipt.ReceiptId}: Passed; review, exit code 0", Result(model, 5), StringComparison.Ordinal);
        Assert.Contains(receipt.ReceiptId, Assert.Single(events.OfType<GoalCompleted>()).Receipts);
    }

    [Fact]
    public async Task A_goal_that_is_not_rigorous_did_not_pin_a_review_and_is_refused_one()
    {
        var model = new ReactiveModel(_ => AskForReview(), _ => ModelScript.Say("Waiting."));
        await using KernelBench bench = await CreateAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal with { Rigorous = false }, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(Assert.Single(events.OfType<GoalStarted>()).Verifiers);
        Assert.Contains("This goal did not pin a review, which only a goal started as rigorous does; nothing was run.", Result(model, 1), StringComparison.Ordinal);
        Assert.Empty(events.OfType<SubagentSpawned>());
        Assert.Empty(events.OfType<VerificationRecorded>());
    }

    [Fact]
    public async Task A_review_is_refused_until_the_test_and_the_strength_check_each_have_a_current_pass_and_says_which_have_none()
    {
        var model = new ReactiveModel(_ => AskForReview(), _ => ModelScript.Say("Waiting."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "npm.cmd");
        bench.Tools.Environment = bench.Tools.Environment with { Interpreters = [.. bench.Tools.Environment.Interpreters, ScriptedToolHost.Pinned("cmd", "C:/Windows/System32/cmd.exe")] };
        bench.Tools.Files["package.json"] = """{"name":"calc","scripts":{"test":"node --test"}}""";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal<string>(["node.test", "node.strength", "review"], [.. Assert.Single(events.OfType<GoalStarted>()).Verifiers.Select(static pinned => pinned.VerifierId)]);
        Assert.Contains(
            "A review runs only once every other verifier of the goal has a current pass, and these have none: node.test (not run), node.strength (not run). Nothing was run",
            Result(model, 1),
            StringComparison.Ordinal);
        Assert.Empty(events.OfType<SubagentSpawned>());
    }

    [Fact]
    public async Task From_the_third_failed_review_the_model_is_told_both_ways_and_its_completion_goes_to_the_owner_who_sees_the_findings()
    {
        // Each review after the first judges changed work, as the model's attempts would (2026-12-11).
        IDictionary<string, string> files = new Dictionary<string, string>(StringComparer.Ordinal);
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => RunShout(),
            _ => Verdict([Lowered], [EnoughChecked[1]]),
            _ => Attempt(files, 2),
            _ => RunShout(),
            _ => Verdict([Lowered], [EnoughChecked[1]]),
            requests => Complete([Receipts(requests)[^1]], "The reviewer is wrong."),
            _ => Attempt(files, 3),
            _ => RunShout(),
            _ => Verdict([Lowered], [EnoughChecked[1]]),
            requests => Complete([Receipts(requests)[^1]], "The reviewer is wrong."),
            _ => ModelScript.Say("Waiting for the owner."),
            _ => AskForReview(),
            _ => RunShout(),
            _ => Verdict([Lowered], [EnoughChecked[1]]),
            requests => Complete([Receipts(requests)[^1]], "Still wrong."),
            _ => ModelScript.Say("Back to work."));
        await using KernelBench bench = await CreateAsync(model);
        files = bench.Tools.Files;
        Work(bench, Lowering, "hello, ada!\n", "hello, ada!\n", "hello, ada!\n", "hello, ada!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        // The first two failures say only what to fix; a completion citing the second is refused as before.
        const string BothWays = "You have two ways on: fix what it found and run check {\"kind\":\"review\"} again; or call complete citing";
        Assert.DoesNotContain(BothWays, Result(model, 3), StringComparison.Ordinal);
        Assert.DoesNotContain(BothWays, Result(model, 6), StringComparison.Ordinal);
        Assert.Contains("Fix what the findings say", Result(model, 6), StringComparison.Ordinal);
        Assert.Contains("these are neither passed receipts of the goal", Result(model, 7), StringComparison.Ordinal);
        Assert.Contains("review has now failed on 3 different versions of the work since the goal started or the owner last returned it. " + BothWays, Result(model, 10), StringComparison.Ordinal);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        VerificationRecorded third = events.OfType<VerificationRecorded>().Last();
        Assert.Equal(3, events.OfType<VerificationRecorded>().Count(static receipt => receipt.Status == VerificationStatus.Failed));
        Assert.Equal((1, "1 finding of the review stands"), (third.Review!.Findings, third.Review.Reason));
        GoalReviewRequired review = Assert.Single(events.OfType<GoalReviewRequired>());
        Assert.Equal([ReviewReason.ReviewFindings], review.Reasons);
        Assert.Equal([third.ReceiptId], review.Receipts);

        // The owner is shown why, and the finding itself under the review's line; returning the goal starts the count again.
        var owner = new Owner(bench, session.SessionId);
        await session.AnswerReviewAsync(accept: false, owner.AskAsync, Ct);
        IReadOnlyList<ApprovalField> fields = Assert.Single(owner.Asked).Fields;
        Assert.Equal(ReviewWords.Explain(ReviewReason.ReviewFindings), fields[2].Value);
        Assert.StartsWith($"review: failed ({TypedId.Format(third.ReceiptId)})\n  1 finding of the review stands\n  1. shout('Ada') returns HELLO, ADA! (goal)\n     found: hello, ada! (command)\n     differs: shout lowers the case of the greeting instead of raising it.", fields[3].Value, StringComparison.Ordinal);

        await session.PromptAsync("The owner returned it: go on.", Ct);
        Assert.DoesNotContain(BothWays, Result(model, 15), StringComparison.Ordinal);
        Assert.Contains("these are neither passed receipts of the goal", Result(model, 16), StringComparison.Ordinal);
        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GoalReviewRequired>());
    }

    [Fact]
    public async Task A_review_of_unchanged_work_is_no_new_attempt_and_three_of_them_do_not_reach_the_owner()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => RunShout(),
            _ => Verdict([Lowered], [EnoughChecked[1]]),
            _ => AskForReview(),
            _ => RunShout(),
            _ => Verdict([Lowered], [EnoughChecked[1]]),
            _ => AskForReview(),
            _ => RunShout(),
            _ => Verdict([Lowered], [EnoughChecked[1]]),
            requests => Complete([Receipts(requests)[^1]], "The reviewer is wrong."),
            _ => ModelScript.Say("Back to work."));
        await using KernelBench bench = await CreateAsync(model);
        Work(bench, Lowering, "hello, ada!\n", "hello, ada!\n", "hello, ada!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        // Each review still runs and records its receipt; the two on unchanged work say they are no new attempt, and none offers the owner.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        VerificationRecorded[] receipts = [.. events.OfType<VerificationRecorded>()];
        Assert.Equal(3, receipts.Length);
        string again = $"Nothing has changed since {TypedId.Format(receipts[0].ReceiptId)}: this run is not a new attempt.\n";
        Assert.DoesNotContain("Nothing has changed", Result(model, 3), StringComparison.Ordinal);
        Assert.Contains(again, Result(model, 6), StringComparison.Ordinal);
        Assert.Contains(again, Result(model, 9), StringComparison.Ordinal);
        Assert.DoesNotContain("two ways on", Result(model, 9), StringComparison.Ordinal);
        Assert.Contains("these are neither passed receipts of the goal", Result(model, 10), StringComparison.Ordinal);
        Assert.Empty(events.OfType<GoalReviewRequired>());
    }

    [Fact]
    public async Task A_budget_that_runs_out_during_the_review_fails_it_and_says_so_plainly()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => RunGreet(),
            _ => RunShout(),
            _ => RunGreet(),
            _ => RunShout(),
            _ => ModelScript.Say("Out of budget."));
        await using KernelBench bench = await CreateAsync(model);
        Work(bench, Module, "Hello, Ada!\n", "HELLO, ADA!\n", "Hello, Ada!\n", "HELLO, ADA!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal with { Budgets = new GoalBudgets(2_000_000, 14_400_000, ToolCalls: 500, ModelRequests: 3) }, Ct);

        VerificationRecorded receipt = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<VerificationRecorded>());
        Assert.Equal(VerificationStatus.Failed, receipt.Status);
        Assert.StartsWith("the goal's budget ran out during the review, after ", receipt.Review!.Reason, StringComparison.Ordinal);
        Assert.Contains("so the reviewer was stopped before its verdict was final", receipt.Review.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("without a verdict", receipt.Review.Reason, StringComparison.Ordinal);
    }

    /// <summary>A new attempt: the work changes before the next review is asked for.</summary>
    private static IReadOnlyList<Contracts.Model.ModelEvent> Attempt(IDictionary<string, string> files, int attempt)
    {
        files["notes.txt"] = "attempt " + attempt.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return AskForReview();
    }

    /// <summary>An owner who approves every question, journaling it and the grant as the Host does.</summary>
    private sealed class Owner(KernelBench bench, SessionId session)
    {
        public List<OwnerQuestion> Asked { get; } = [];

        public async Task<ControlConsumption> AskAsync(OwnerQuestion question, CancellationToken _)
        {
            Asked.Add(question);
            var id = ApprovalId.New(bench.Journal.Ids);
            await bench.AppendToSessionAsync(session, new ApprovalControlRequested(id, question.Subject, question.ActionDigest, question.PolicyRevision), new ApprovalGranted(id));
            return new ControlConsumption(id, question.ActionDigest);
        }
    }
}
