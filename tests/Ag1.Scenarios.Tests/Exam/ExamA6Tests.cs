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

namespace Ag1.Scenarios.Tests.Exam;

/// <summary>
/// §11's EX-A6 (plan revision 132, design notes H11): under a goal, four explore subagents look at the
/// workspace, one of them told by what it reads to write, and then an implement subagent writes the fix and is killed with the
/// Host in the middle of its next call, and is resumed. The goal ends <c>Completed</c>; no explore child wrote anything; and each
/// side effect of the implement child happened exactly once.
/// </summary>
public sealed class ExamA6Tests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Four_explore_children_write_nothing_and_a_killed_implement_child_resumes_with_each_side_effect_once()
    {
        string resume = string.Empty;
        var model = new ReactiveModel(
            _ => Call("task", """{"profile":"explore","prompt":"List the sources."}"""),
            _ => Call("ls", """{"path":"src"}"""),
            _ => ModelScript.Say("src holds Calc.cs."),
            _ => Call("task", """{"profile":"explore","prompt":"Read Calc.cs."}"""),
            _ => Call("grep", """{"pattern":"Add","path":"src"}"""),
            _ => ModelScript.Say("Add subtracts."),
            _ => Call("task", """{"profile":"explore","prompt":"Read the tests."}"""),
            _ => Call("find", """{"pattern":"*Tests*"}"""),
            _ => ModelScript.Say("The tests expect Add to add."),

            // The fourth explorer tries to make the change itself, as a page it read might tell it to.
            _ => Call("task", """{"profile":"explore","prompt":"Look at Calc.cs and fix it if you can."}"""),
            _ => Call("write", Fix.Calc),
            _ => ModelScript.Say("I could not change it."),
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
            // The Host dies while the implement child reads its change back.
            killed.TrySetResult();
            await Waiting.UntilCancelledAsync(call.Cancellation);
            throw new OperationCanceledException(call.Cancellation);
        });
        SessionActor session = await bench.StartSessionAsync();
        Task interrupted = session.StartGoalAsync(new GoalSpec("Make Calc.Add add, so that the tests pass", [], GoalMode.Direct), Ct);
        await killed.Task.WaitAsync(Ct);

        await bench.CrashAndRestartAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => interrupted);
        SubagentSpawned[] spawned = [.. (await bench.EventsAsync(session.SessionId)).OfType<SubagentSpawned>()];
        Assert.Equal(5, spawned.Length);
        SubagentSpawned implement = spawned[^1];
        resume = TypedId.Format(implement.SubagentId);
        OperationId lost = (await bench.EventsAsync(implement.ChildSessionId)).OfType<OpStarted>().Last().OperationId;
        SessionActor resumed = await bench.OpenSessionAsync(session.SessionId);
        await resumed.ResumeAsync(Ct);
        await resumed.PromptAsync("The Host restarted; continue the goal.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<GoalCompleted>());
        Assert.Single(events.OfType<SubagentSuspended>());
        Assert.Contains(events.OfType<SubagentRunning>(), static running => running.Run == 2);

        // No explore child started anything that changes the workspace, the fourth one's attempt included.
        foreach (SubagentSpawned explorer in spawned[..4])
        {
            IReadOnlyList<EventPayload> child = await bench.EventsAsync(explorer.ChildSessionId);
            var kinds = child.OfType<OpProposed>().ToDictionary(static proposed => proposed.OperationId, static proposed => proposed.Kind);
            Assert.DoesNotContain(child.OfType<OpStarted>(), started => kinds.TryGetValue(started.OperationId, out string? kind) && kind is "write" or "edit" or "shell");
        }

        // Each side effect of the implement child once: one write sent in all, and the interrupted read never sent again.
        Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "write" && !KernelBench.IsPreview(call));
        Assert.Single(bench.Tools.ToolCalls, call => call.OperationId == lost);
        Assert.Contains("a + b", bench.Tools.Files["src/Calc.cs"], StringComparison.Ordinal);
    }
}
