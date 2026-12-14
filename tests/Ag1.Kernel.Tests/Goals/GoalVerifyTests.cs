using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// Checks under a goal (design spec P4.4 contracts 1 and 8; plan revision 43, design notes
/// G5, R6 to R8): a check moves an executing goal to verifying and a change moves it back; a check runs only a verifier
/// the goal pinned, as it pinned it; its receipt names the goal, carries the goal's configuration, and is a baseline
/// until a write or edit of the goal starts.
/// </summary>
public sealed class GoalVerifyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Direct => new("Pass the tests", [], GoalMode.Direct);

    [Fact]
    public async Task A_check_verifies_a_change_resumes_the_work_and_receipts_name_the_goal_and_whether_they_are_baselines()
    {
        var model = new ReactiveModel(
            _ => Call("check", """{"kind":"test"}"""),
            _ => Call("read", """{"path":"App.csproj"}"""),
            _ => Call("write", """{"path":"go.mod","content":"module example.com/app","expectedSha256":"absent"}"""),
            _ => Call("check", """{"kind":"test","verifier":"dotnet"}"""),
            _ => ModelScript.Say("Verified."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe", "go.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalStarted goal = Assert.Single(events.OfType<GoalStarted>());
        OperationId[] checks = [.. events.OfType<OpProposed>().Where(static proposed => proposed.Kind is "check").Select(static proposed => proposed.OperationId)];
        OperationId write = events.OfType<OpProposed>().Single(static proposed => proposed.Kind is "write").OperationId;

        // Executing, then verifying at the first check, executing again at the write, verifying again at the second check.
        Assert.Equal(
            ["verifying", "executing", "verifying"],
            events.Where(static payload => payload is GoalVerifying or GoalExecuting).Select(static payload => payload is GoalVerifying ? "verifying" : "executing"),
            StringComparer.Ordinal);
        Assert.Equal(new GoalVerifying(goal.GoalId), events[Index(events, payload => payload is OpProposed proposed && proposed.OperationId == checks[0]) - 1]);
        // The change resumes the work right before it is proposed, its dry run first; the read before it does not.
        Assert.Equal("write.preview", ((OpProposed)events[Index(events, static payload => payload is GoalExecuting) + 1]).Kind);
        Assert.True(Index(events, static payload => payload is GoalExecuting) < Index(events, payload => payload is OpProposed proposed && proposed.OperationId == write));

        VerificationRecorded[] receipts = [.. events.OfType<VerificationRecorded>()];
        Assert.Equal([(goal.GoalId, true), (goal.GoalId, false)], receipts.Select(static receipt => (receipt.GoalId!.Value, receipt.Baseline)));
        // go.mod arrived after the goal started, so today's verifiers are not the goal's; the receipts carry the goal's.
        Assert.All(receipts, receipt => Assert.Equal(goal.VerifierConfigDigest, receipt.VerifierConfigDigest));
        Assert.Equal(["dotnet.build", "dotnet.test"], goal.Verifiers.Select(static verifier => verifier.VerifierId), StringComparer.Ordinal);

        // The receipts are progress: the turn's triple names their statuses and ids (R9).
        TurnEnded ended = Assert.Single(events.OfType<TurnEnded>());
        Assert.NotEqual(Sha256Digest.Compute("""[{"status":"None","verifier":"dotnet.build"},{"status":"None","verifier":"dotnet.test"}]"""u8), ended.VerificationStatus);
    }

    [Fact]
    public async Task Under_a_goal_a_verifier_changed_since_it_was_pinned_or_never_pinned_does_not_run()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Say("Started."),
            _ => Call("check", """{"kind":"test","verifier":"dotnet"}"""),
            _ => Call("check", """{"kind":"test","verifier":"go"}"""),
            _ => ModelScript.Say("Refused."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe", "go.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(Direct, Ct);

        // dotnet.exe is a different file now, and go.mod arrived after the goal started.
        bench.Tools.Environment = bench.Tools.Environment with
        {
            Interpreters = [.. bench.Tools.Environment.Interpreters.Select(static pinned => pinned.Shell is "program:dotnet.exe" ? pinned with { Sha256 = Sha256Digest.Compute("updated"u8) } : pinned)],
        };
        bench.Tools.Files["go.mod"] = "module example.com/app";
        await session.PromptAsync("check it", Ct);

        Assert.Empty(bench.Tools.ToolCalls);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal([ErrorCodes.VerifierUnavailable.Value, ErrorCodes.VerifierUnavailable.Value], events.OfType<OpFailed>().Select(static failed => failed.ErrorCode), StringComparer.Ordinal);
        Assert.Contains("The verifier dotnet.test has changed since goal", Result(model, 2), StringComparison.Ordinal);
        Assert.Contains("did not pin the verifier go.test", Result(model, 3), StringComparison.Ordinal);
        Assert.Empty(events.OfType<GoalVerifying>());
    }

    [Fact]
    public async Task While_planned_a_check_runs_read_only_moves_no_phase_and_its_receipt_is_a_baseline()
    {
        var model = new ReactiveModel(_ => Call("check", """{"kind":"test"}"""), _ => ModelScript.Say("Measured."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct with { Mode = GoalMode.PlanFirst }, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(ContainmentTier.ReadOnly, Assert.Single(bench.Tools.ToolCalls).Tier);
        Assert.DoesNotContain(events, static payload => payload is GoalVerifying or GoalExecuting);
        VerificationRecorded receipt = Assert.Single(events.OfType<VerificationRecorded>());
        Assert.Equal((true, Assert.Single(events.OfType<GoalStarted>()).GoalId), (receipt.Baseline, receipt.GoalId!.Value));
    }
}
