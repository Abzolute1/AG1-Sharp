using Ag1.Contracts.Events;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Scenarios.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Scenarios.Tests.Scenarios.P4;

/// <summary>
/// Scenario S5 (design spec P4.7, AC-4.21; plan revision 53): the model runs the same failing command again and
/// again, changing nothing. The repetition guard refuses it once it has failed twice the same way, and a second
/// refusal stalls the goal: <c>Stalled(Repetition)</c> (or, had the turns ended first, <c>Stalled(NoProgress)</c>).
/// Nothing more runs for the goal.
/// </summary>
public sealed class S5Tests
{
    private const string Failing = """{"command":"dotnet test"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_model_looping_on_the_same_failing_command_stalls_the_goal()
    {
        var model = new ReactiveModel(
            _ => Call("shell", Failing),
            _ => Call("shell", Failing),
            _ => Call("shell", Failing),
            _ => Call("shell", Failing),
            _ => Call("shell", Failing),
            _ => Call("shell", Failing),
            _ => ModelScript.Say("Still failing."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { Context = ScenarioWindow.Options };
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Environment = new([Domain.Containment.ContainmentTier.ReadOnly, Domain.Containment.ContainmentTier.Write], [new ScriptedToolHost().Environment.Interpreters[0], Pin("dotnet.exe")]);
        FixtureWorkspace.Load(bench.Tools);
        bench.Tools.On("shell", static call => ScriptedToolHost.RunAsync(call, "1 failed: Two_and_two_make_four\n", exitCode: 1));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Make the tests pass", [], GoalMode.Direct), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);

        // R7 runs only when R1 to R6 cannot bring a request under its target: never in this scenario (AC-4.28).
        Assert.Empty(events.OfType<CompactionActivated>());
        GoalStalled stalled = Assert.Single(events.OfType<GoalStalled>());
        Assert.Contains(stalled.Reason, (StallReason[])[StallReason.Repetition, StallReason.NoProgress]);
        Assert.True(events.OfType<GuardBlocked>().Count() >= 2);
        Assert.Equal(2, bench.Tools.ToolCalls.Count(static call => call.Tool is "shell"));
        Assert.Empty(events.OfType<GoalCompleted>());
    }
}
