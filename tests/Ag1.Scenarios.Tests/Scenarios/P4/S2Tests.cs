using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Scenarios.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Scenarios.Tests.Scenarios.P4;

/// <summary>
/// Scenario S2 (design spec P4.7, AC-4.21; plan revision 53): the Host is killed while the goal executes, in the
/// middle of a check; after the restart the session is resumed and the goal continues. It ends <c>Completed</c>, and
/// the check that was interrupted is never run again.
/// </summary>
public sealed class S2Tests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_goal_interrupted_by_a_kill_is_resumed_and_completes_without_running_the_interrupted_check_again()
    {
        var model = new ReactiveModel(
            _ => Call("write", Fix.Calc),
            _ => Check("build"),
            _ => Check("build"),
            _ => Check("test"),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Done after the restart."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { Context = ScenarioWindow.Options };
        await AutonomousAsync(bench, model, "dotnet.exe");
        FixtureWorkspace.Load(bench.Tools);
        var killed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int checks = 0;
        bench.Tools.On("check", async call =>
        {
            if (Interlocked.Increment(ref checks) == 1)
            {
                // The Host dies here, while the check runs.
                killed.TrySetResult();
                await Waiting.UntilCancelledAsync(call.Cancellation);
                throw new OperationCanceledException(call.Cancellation);
            }

            return await ScriptedToolHost.RunAsync(call, "Passed!\n", exitCode: 0);
        });
        SessionActor session = await bench.StartSessionAsync();
        Task interrupted = session.StartGoalAsync(new GoalSpec("Make Calc.Add add, so that the tests pass", [], GoalMode.Direct), Ct);
        await killed.Task.WaitAsync(Ct);

        await bench.CrashAndRestartAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => interrupted);
        OperationId lost = (await bench.EventsAsync(session.SessionId)).OfType<OpStarted>().Last().OperationId;
        SessionActor resumed = await bench.OpenSessionAsync(session.SessionId);
        await resumed.ResumeAsync(Ct);
        await resumed.PromptAsync("The Host restarted; continue the goal.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);

        // R7 runs only when R1 to R6 cannot bring a request under its target: never in this scenario (AC-4.28).
        Assert.Empty(events.OfType<CompactionActivated>());
        Assert.Single(events.OfType<GoalCompleted>());
        Assert.Single(bench.Tools.ToolCalls, call => call.OperationId == lost);
        Assert.DoesNotContain(events.OfType<OpSucceeded>(), succeeded => succeeded.OperationId == lost);
        Assert.Equal(3, checks);
        Assert.Contains("a + b", bench.Tools.Files["src/Calc.cs"], StringComparison.Ordinal);
    }
}
