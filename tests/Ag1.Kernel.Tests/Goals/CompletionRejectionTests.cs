using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// The completion transaction's rejections (design spec P4.4 contract 10, rows 1 to 3; plan revision 46, T1, T2, R1):
/// an operation of the goal still pending, evidence that is not a passed receipt of the goal, a pinned verifier with no
/// passed receipt cited. Each settles the operation failed with <c>AG1-GOL-004</c>, in the batch of
/// <c>goal.committing</c> and <c>goal.commit_rejected</c>, and the goal executes again. A goal that is not being
/// verified does not commit at all.
/// </summary>
public sealed class CompletionRejectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Direct => new("Pass the tests", [], GoalMode.Direct);

    [Fact]
    public async Task Evidence_that_is_not_a_passed_receipt_of_the_goal_is_rejected_and_the_goal_executes_again()
    {
        var outcomes = new Queue<Func<ScriptedCall, ValueTask<ToolHostResult>>>([call => ScriptedToolHost.RunAsync(call, "1 failed\n", exitCode: 1), call => ScriptedToolHost.RunAsync(call, "Passed!\n", exitCode: 0)]);
        string[] receipts = [];
        var model = new ReactiveModel(
            _ => Check("test"),
            _ => Check("build"),
            requests =>
            {
                receipts = Receipts(requests);
                return Complete([receipts[0], receipts[1], Nowhere]);
            },
            _ => ModelScript.Say("Rejected."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.On("check", call => outcomes.Dequeue()(call));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalId goal = Assert.Single(events.OfType<GoalStarted>()).GoalId;
        OperationId complete = events.OfType<OpProposed>().Single(static proposed => proposed.Kind is "complete").OperationId;
        int committing = Index(events, payload => payload is GoalCommitting);
        Assert.Equal(new GoalCommitting(goal, complete), events[committing]);
        Assert.Equal(new GoalCommitRejected(goal, CommitRejection.EvidenceMissing), events[committing + 1]);
        Assert.Equal((complete, ErrorCodes.GoalCommitRejected.Value), (((OpFailed)events[committing + 2]).OperationId, ((OpFailed)events[committing + 2]).ErrorCode));

        // The failed receipt and the id of nothing are named; the goal is executing again.
        string result = Result(model, 3);
        Assert.Contains($"these are neither passed receipts of the goal nor ones its baseline subtracts: {receipts[0]}, {Nowhere}", result, StringComparison.Ordinal);
        Assert.Contains("It is executing again", result, StringComparison.Ordinal);
        Assert.Contains("[executing]", model.Requests[3].Messages.OfType<Contracts.Model.TailMessage>().Last().Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pinned_verifier_without_a_cited_passed_receipt_is_unmet_even_one_that_failed_at_baseline_too()
    {
        // AC-4.13 is not met (plan revision 46): a verifier whose last run failed blocks completion, baseline or not.
        var outcomes = new Queue<Func<ScriptedCall, ValueTask<ToolHostResult>>>([call => ScriptedToolHost.RunAsync(call, "1 failed\n", exitCode: 1), call => ScriptedToolHost.RunAsync(call, "Built\n", exitCode: 0)]);
        var model = new ReactiveModel(
            _ => Check("test"),
            _ => Check("build"),
            requests => Complete([Receipts(requests)[1]]),
            _ => ModelScript.Say("Unmet."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.On("check", call => outcomes.Dequeue()(call));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(CommitRejection.VerifierUnmet, Assert.Single(events.OfType<GoalCommitRejected>()).Reason);
        Assert.Contains("these pinned verifiers have no cited receipt that passed or that the baseline subtracts: dotnet.test", Result(model, 3), StringComparison.Ordinal);
        Assert.True(Assert.Single(events.OfType<VerificationRecorded>(), static receipt => receipt.Status == VerificationStatus.Failed).Baseline);
    }

    [Fact]
    public async Task A_non_negotiable_requirement_needs_a_fresh_pass_and_not_a_baseline_subtraction()
    {
        // A baseline failure can still be disclosed as old debt for ordinary verification. It can never prove a claim
        // such as "the shipped corpus is real": that requires its named verifier to pass in the current workspace.
        var outcomes = new Queue<Func<ScriptedCall, ValueTask<ToolHostResult>>>([call => ScriptedToolHost.RunAsync(call, "1 failed\n", exitCode: 1), call => ScriptedToolHost.RunAsync(call, "Built\n", exitCode: 0)]);
        string[] receipts = [];
        var model = new ReactiveModel(
            _ => Check("test"),
            _ => Check("build"),
            requests =>
            {
                receipts = Receipts(requests);
                return Complete(receipts);
            },
            _ => ModelScript.Say("The proof is missing."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.On("check", call => outcomes.Dequeue()(call));
        SessionActor session = await bench.StartSessionAsync();
        GoalSpec required = Direct with { Requirements = [new GoalRequirement("puzzles", "Use the checked puzzle corpus.", "dotnet.test")] };

        await session.StartGoalAsync(required, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.Empty(events.OfType<GoalCommitting>());
        Assert.Contains(events.OfType<OpProposed>(), static proposed => string.Equals(proposed.Kind, CompleteCalls.RefusedKind, StringComparison.Ordinal));
        Assert.Contains("[puzzles] Use the checked puzzle corpus. (requires a fresh passed dotnet.test receipt)", Result(model, 3), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_passed_receipt_from_before_the_goal_is_no_evidence_of_it()
    {
        string[] receipts = [];
        var model = new ReactiveModel(
            _ => Check("test"),
            _ => ModelScript.Say("Passed before."),
            _ => Check("build"),
            _ => Check("test"),
            requests =>
            {
                receipts = Receipts(requests);
                return Complete(receipts);
            },
            _ => ModelScript.Say("Foreign."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;

        // check is shown with a goal (row D-P8-102); a receipt from outside this goal is what is tested, so every tool is shown.
        bench.ShowEveryTool();
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("check first", Ct);

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Null(events.OfType<VerificationRecorded>().First().GoalId);
        Assert.Equal(CommitRejection.EvidenceMissing, Assert.Single(events.OfType<GoalCommitRejected>()).Reason);
        Assert.Contains($"these are neither passed receipts of the goal nor ones its baseline subtracts: {receipts[0]};", Result(model, 5), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_operation_of_the_goal_that_has_not_ended_rejects_the_commit()
    {
        var model = new ReactiveModel(
            _ => Check("build"),
            _ => Check("test"),
            _ => ModelScript.Say("Checked."),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Pending."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(Direct, Ct);

        // An operation of the goal, proposed from outside the turn, that never ends.
        var stuck = new OperationId(987_654);
        await bench.AppendToSessionAsync(session.SessionId, new OpProposed(stuck, "read", Sha256Digest.Compute("key"u8), Sha256Digest.Compute("action"u8)) { Tier = ContainmentTier.ReadOnly });
        await session.PromptAsync("complete it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(CommitRejection.OperationsPending, Assert.Single(events.OfType<GoalCommitRejected>()).Reason);
        Assert.Contains($"operations or background jobs of the goal have not ended: {stuck}", Result(model, 4), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_goal_that_is_not_being_verified_does_not_commit_and_nobody_is_asked()
    {
        var model = new ReactiveModel(
            _ => Complete([]),
            _ => ModelScript.Say("No goal."),
            _ => Complete([]),
            _ => ModelScript.Say("Not verified."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        Configure(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("complete", Ct);
        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal(2, events.OfType<OpProposed>().Count(static proposed => proposed.Kind is CompleteCalls.RefusedKind));
        Assert.Empty(events.OfType<GoalCommitting>());
        // With no goal, complete is not shown (row D-P8-102): the call is refused as a tool not offered now, with what to do instead.
        Assert.Contains("complete is offered only while a goal runs; this session has none. Just answer the user.", Result(model, 1), StringComparison.Ordinal);
        Assert.Contains("The goal is executing, not verifying", Result(model, 3), StringComparison.Ordinal);
    }
}
