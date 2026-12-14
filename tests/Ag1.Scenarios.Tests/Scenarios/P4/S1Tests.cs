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
/// Scenario S1 (design spec P4.7, AC-4.21; plan revision 53): a plan-first goal; the model tries to write while
/// the goal is planned, and the write is refused before anything is sent (F-3, in T1); the plan is accepted; the model
/// implements the fix and the tests pass; the goal ends <c>Completed</c>, with no write sent before <c>plan.submitted</c>.
/// </summary>
public sealed class S1Tests
{
    private const string Fix = """{"path":"src/Calc.cs","content":"namespace App;\n\npublic static class Calc\n{\n    public static int Add(int a, int b) => a + b;\n}\n","expectedSha256":"HASH"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_plan_first_goal_refuses_a_write_while_planned_and_completes_after_its_plan_is_accepted()
    {
        var model = new ReactiveModel(
            _ => Call("write", """{"path":"plan.md","content":"planned","expectedSha256":"absent"}"""),
            _ => Call("submit_plan", """{"op":"add","items":[{"text":"Fix Calc.Add","produces":["src/Calc.cs"],"verifier":"dotnet.test"}]}"""),
            _ => Call("submit_plan", """{"op":"submit","title":"Make Add add"}"""),
            _ => Call("write", Fix.Replace("HASH", ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(OriginalCalc)), StringComparison.Ordinal)),
            _ => Check("build"),
            _ => Check("test"),
            _ => Call("todo", """{"op":"update","match_text":"S1: Fix Calc.Add","status":"done"}"""),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Done: Add adds, and the tests pass."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { Context = ScenarioWindow.Options };
        await AutonomousAsync(bench, model, "dotnet.exe");
        FixtureWorkspace.Load(bench.Tools);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Make Calc.Add add, so that the tests pass", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);

        // R7 runs only when R1 to R6 cannot bring a request under its target: never in this scenario (AC-4.28).
        Assert.Empty(events.OfType<CompactionActivated>());
        GoalStarted goal = Assert.Single(events.OfType<GoalStarted>());
        Assert.Single(events.OfType<GoalCompleted>(), completed => completed.GoalId == goal.GoalId);

        // The write while planned is refused, since write is not shown then (2026-12-10), and never sent; the one write sent comes after
        // the plan's submission.
        Assert.Contains(events.OfType<OpProposed>(), static proposed => proposed.Kind is "write.refused");
        int submitted = Index(events, static payload => payload is GoalPlanSubmitted);
        OpProposed[] writes = [.. events.OfType<OpProposed>().Where(static proposed => proposed.Kind is "write")];
        OpStarted[] started = [.. events.OfType<OpStarted>().Where(start => writes.Any(write => write.OperationId == start.OperationId))];
        Assert.All(started, start => Assert.True(Index(events, payload => ReferenceEquals(payload, start)) > submitted));
        Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "write" && !KernelBench.IsPreview(call));
        Assert.Contains("a + b", bench.Tools.Files["src/Calc.cs"], StringComparison.Ordinal);
    }

    private static string OriginalCalc => "namespace App;\n\npublic static class Calc\n{\n    public static int Add(int a, int b) => a - b;\n}\n";
}
