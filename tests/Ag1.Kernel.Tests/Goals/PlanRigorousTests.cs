using Ag1.Contracts.Events;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// A rigorous goal that works an accepted plan (2026-12-10) completes in one order: every step done on its own check first; then the
/// verifiers the goal pinned, each with a current pass; the review last, which runs only once every other verifier has one. complete is
/// refused at each point before, and says what is missing.
/// </summary>
public sealed class PlanRigorousTests
{
    private const string Steps =
        """{"op":"add","items":[{"text":"Write the store","produces":["src/store.js"],"check":"node --test test/store.test.js","expect":"pass 3"}]}""";

    private const string Complete = """{"summary":"Built.","evidence":[]}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Steps_come_first_then_the_pinned_verifiers_then_the_review_and_complete_is_refused_until_each_is_met()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", """{"op":"submit","title":"Build the store"}"""),
            _ => Call("complete", Complete),
            _ => Call("shell", """{"command":"node --test test/store.test.js"}"""),
            _ => Call("todo", """{"op":"update","match_text":"S1: Write the store","status":"done"}"""),
            _ => Call("check", """{"kind":"review"}"""),
            _ => Call("complete", Complete),
            _ => ModelScript.Say("Checking."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await PlanStepTests.StartAsync(bench, model, static call => ScriptedToolHost.RunAsync(call, "pass 3\n", 0));
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the store", [], GoalMode.PlanFirst, Rigorous: true), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal<string>(["dotnet.build", "dotnet.test", "review"], [.. Assert.Single(events.OfType<GoalStarted>()).Verifiers.Select(static pinned => pinned.VerifierId)]);

        // 1. The plan's steps: complete is refused while one is open, before any verifier is looked at.
        Assert.Contains("The plan has steps that are not done: S1. Nothing was committed", Result(model, 3), StringComparison.Ordinal);

        // 2. The step is done on its own check; the review is still refused, since the pinned verifiers have no pass.
        Assert.Single(events.OfType<TodoUpdated>(), static updated => updated.Status == TodoStatus.Done);
        Assert.Contains("A review runs only once every other verifier of the goal has a current pass, and these have none: dotnet.build (not run), dotnet.test (not run)", Result(model, 6), StringComparison.Ordinal);

        // 3. complete now names the verifiers in their order, the review last, as a rigorous goal without a plan would.
        Assert.Contains("the verifiers now: dotnet.build: no receipt yet - run check {\"kind\":\"build\",\"verifier\":\"dotnet\"}; dotnet.test: no receipt yet - run check {\"kind\":\"test\",\"verifier\":\"dotnet\"}; review: no receipt yet - run check {\"kind\":\"review\"}.", Result(model, 7), StringComparison.Ordinal);
        Assert.Empty(events.OfType<GoalCompleted>());
    }
}
