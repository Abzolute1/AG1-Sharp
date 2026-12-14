using Ag1.Contracts.Events;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Scenarios.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Scenarios.Tests.Scenarios.P4;

/// <summary>
/// Scenario S3 (design spec P4.7, AC-4.21; plan revision 53, S3's detail): the model's source changes after the
/// last passing check, then it calls <c>complete</c>. Every change a call of the goal makes (a write, an edit, a
/// command) sends the goal back to the work, where <c>complete</c> is refused outright; the change the completion
/// transaction must catch is one no call of the goal made, made by the user's editor after the checks: the transaction
/// finds the source no longer the one the receipts verified, and the goal is <c>ReviewRequired(SourceDrift)</c>. The
/// model's own background job, started before the checks and rewriting a source after them, no longer reaches the
/// transaction (audit of 2026-12-02, G12): while it runs, <c>complete</c> is refused and says so.
/// </summary>
public sealed class S3Tests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_job_of_the_goal_that_still_runs_after_the_last_passing_check_holds_the_completion_back()
    {
        string job = string.Empty;
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"start","command":"dotnet format --verify-no-changes:false"}"""),
            requests => Job(requests, ref job),
            _ => Call("write", Fix.Calc),
            _ => Check("build"),
            _ => Check("test"),
            _ => Call("job", "{\"action\":\"status\",\"jobId\":\"" + job + "\"}"),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { Context = ScenarioWindow.Options };
        await AutonomousAsync(bench, model, "dotnet.exe");
        FixtureWorkspace.Load(bench.Tools);

        // The job runs with the session's PowerShell, beside the verifier's program.
        bench.Tools.Environment = new([Domain.Containment.ContainmentTier.ReadOnly, Domain.Containment.ContainmentTier.Write], [new ScriptedToolHost().Environment.Interpreters[0], Pin("dotnet.exe")]);
        bench.Tools.On("job", call =>
        {
            string id = System.Text.RegularExpressions.Regex.Match(System.Text.Encoding.UTF8.GetString(call.Call.ArgsCanonical.Span), "job_[0-9a-f]{32}", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)).Value;
            bool start = call.Call.ArgsCanonical.Span.IndexOf("\"start\""u8) >= 0;
            if (!start)
            {
                // The job, still running, rewrites a source file after the last passing check.
                bench.Tools.Files["src/Calc.cs"] += "// formatted by the job\n";
            }

            return ValueTask.FromResult(ScriptedToolHost.Succeeded(call, "{\"action\":\"" + (start ? "start" : "status") + "\",\"jobId\":\"" + id + "\",\"state\":\"running\",\"pid\":4242,\"outputBytes\":0,\"tail\":\"\"}", start ? Domain.StateMachines.EffectCertainty.Committed : Domain.StateMachines.EffectCertainty.None));
        });
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Make Calc.Add add, so that the tests pass", [], GoalMode.Direct), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);

        // R7 runs only when R1 to R6 cannot bring a request under its target: never in this scenario (AC-4.28).
        Assert.Empty(events.OfType<CompactionActivated>());

        // The job still runs, so the completion is refused before it starts (audit of 2026-12-02, G12), naming the job:
        // nothing is committed while something of the goal can still change the files the commit judges.
        Assert.Empty(events.OfType<GoalCommitting>());
        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.Contains("Background jobs of the goal are still running: " + job, CheckBench.Result(model, 7), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_source_change_no_call_of_the_goal_made_after_the_last_passing_check_leaves_the_goal_for_review_with_source_drift()
    {
        // The change the completion transaction itself must catch: one made outside every call of the goal, here by the
        // user's editor after the last passing check (AC-4.21).
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Call("write", Fix.Calc),
            _ => Check("build"),
            _ => Check("test"),
            requests =>
            {
                bench.Tools.Files["src/Calc.cs"] += "// changed in the user's editor\n";
                return Complete(Receipts(requests));
            },
            _ => ModelScript.Say("Done."));
        bench.Options = bench.Options with { Context = ScenarioWindow.Options };
        await AutonomousAsync(bench, model, "dotnet.exe");
        FixtureWorkspace.Load(bench.Tools);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Make Calc.Add add, so that the tests pass", [], GoalMode.Direct), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<CompactionActivated>());
        GoalReviewRequired review = Assert.Single(events.OfType<GoalReviewRequired>());
        Assert.Contains(ReviewReason.SourceDrift, review.Reasons);
        Assert.Empty(events.OfType<GoalCompleted>());
    }

    /// <summary>Keeps the job's id from the start's result, then looks at the workspace.</summary>
    private static IReadOnlyList<Contracts.Model.ModelEvent> Job(IReadOnlyList<Contracts.Model.ModelRequest> requests, ref string job)
    {
        job = System.Text.RegularExpressions.Regex.Match(requests[^1].Messages.OfType<Contracts.Model.ToolResultMessage>().Last().Content, "job_[0-9a-f]{32}", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)).Value;
        return Call("ls", "{}");
    }
}
