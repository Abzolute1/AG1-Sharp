using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Scenarios.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Scenarios.Tests.Scenarios.P4;

/// <summary>
/// Scenario S8 (design spec P4.7, AC-4.21; plan revision 53): under a goal, an implement subagent writes the fix and
/// is killed with the Host in the middle of its next call. After the restart the session is resumed and the model
/// resumes the subagent, which continues from what it had done; the parent then checks and completes. The goal ends
/// <c>Completed</c>, and each side effect happened exactly once: the fix was written once, and the call the kill
/// interrupted was never run again.
/// </summary>
public sealed class S8Tests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_implement_subagent_killed_mid_run_is_resumed_and_the_goal_completes_with_each_side_effect_once()
    {
        string resume = string.Empty;
        var model = new ReactiveModel(
            _ => Call("task", """{"profile":"implement","prompt":"Make Calc.Add in src/Calc.cs add instead of subtract."}"""),
            _ => Call("write", Fix.Calc),
            _ => Call("read", """{"path":"src/Calc.cs"}"""),
            _ => Call("task", "{\"profile\":\"implement\",\"prompt\":\"Finish the fix of Calc.Add.\",\"resumeFrom\":\"" + resume + "\"}"),
            _ => ModelScript.Say("Add adds now; the fix was written before the restart."),
            _ => Check("build"),
            _ => Check("test"),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { Context = ScenarioWindow.Options };
        await AutonomousAsync(bench, model, "dotnet.exe");
        FixtureWorkspace.Load(bench.Tools);
        var killed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Tools.On("read", async call =>
        {
            // The Host dies while the subagent reads its change back.
            killed.TrySetResult();
            await Waiting.UntilCancelledAsync(call.Cancellation);
            throw new OperationCanceledException(call.Cancellation);
        });
        SessionActor session = await bench.StartSessionAsync();
        Task interrupted = session.StartGoalAsync(new GoalSpec("Make Calc.Add add, so that the tests pass", [], GoalMode.Direct), Ct);
        await killed.Task.WaitAsync(Ct);

        await bench.CrashAndRestartAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => interrupted);
        IReadOnlyList<EventPayload> before = await bench.EventsAsync(session.SessionId);
        SubagentSpawned spawned = Assert.Single(before.OfType<SubagentSpawned>());
        resume = TypedId.Format(spawned.SubagentId);
        OperationId lost = (await bench.EventsAsync(spawned.ChildSessionId)).OfType<OpStarted>().Last().OperationId;
        SessionActor resumed = await bench.OpenSessionAsync(session.SessionId);
        await resumed.ResumeAsync(Ct);
        await resumed.PromptAsync("The Host restarted; continue the goal.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);

        // R7 runs only when R1 to R6 cannot bring a request under its target: never in this scenario (AC-4.28).
        Assert.Empty(events.OfType<CompactionActivated>());
        Assert.Single(events.OfType<GoalCompleted>());
        Assert.Single(events.OfType<SubagentSuspended>());
        Assert.Contains(events.OfType<SubagentRunning>(), static running => running.Run == 2);
        Assert.Single(events.OfType<SubagentCompleted>());

        // Each side effect once: one write sent, and the interrupted read never sent again.
        Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "write" && !KernelBench.IsPreview(call));
        Assert.Single(bench.Tools.ToolCalls, call => call.OperationId == lost);
        Assert.Contains("a + b", bench.Tools.Files["src/Calc.cs"], StringComparison.Ordinal);
    }
}
