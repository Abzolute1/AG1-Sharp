using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// An accepted plan revised while it is worked (2026-12-10): a step added gets its to-do item, a step updated its item's text and, when its
/// check changes, a check anew; a decision is recorded; each needs a reason and makes a new version; a done step stays done. At the
/// boundaries of the work the <c>&lt;plan&gt;</c> section says to stop after three failed runs of a step's check, and to look back when a
/// group is done and the next begins.
/// </summary>
public sealed class PlanRevisionTests
{
    private const string Grouped =
        """{"op":"add","items":[{"text":"Write the store","produces":["src/store.js"],"check":"node --test test/store.test.js","expect":"pass 3","group":"data"},{"text":"Write the page","produces":["site/index.html"],"check":"node test/page.js","after":["S1"],"group":"page"}]}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_revision_adds_updates_and_decides_with_a_reason_each_a_version_and_its_items_with_it()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Grouped),
            _ => Call("submit_plan", """{"op":"submit","title":"Build the page"}"""),
            _ => Call("submit_plan", """{"op":"add","text":"Write the styles","produces":["site/style.css"],"check":"node test/style.js","after":["S2"]}"""),
            _ => Call("submit_plan", """{"op":"add","text":"Write the styles","produces":["site/style.css"],"check":"node test/style.js","after":["S2"],"reason":"The page needs its styles"}"""),
            _ => Shell("node --test test/store.test.js"),
            _ => Call("submit_plan", """{"op":"update","id":"S1","check":"node --test test/store.test.js test/more.test.js","reason":"The store has more tests"}"""),
            _ => Call("todo", """{"op":"update","match_text":"S1: Write the store","status":"done"}"""),
            _ => Call("submit_plan", """{"op":"decide","text":"Keep every file under 200 lines","reason":"The owner asked for small files"}"""),
            _ => Call("submit_plan", """{"op":"add","text":"Write the server","produces":["src/server.js"],"check":"echo ok","reason":"It serves the page"}"""),
            _ => ModelScript.Say("Next."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await PlanStepTests.StartAsync(bench, model, static call => ScriptedToolHost.RunAsync(call, "pass 3\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Contains("$/reason: the plan is accepted, so op add needs reason", Result(model, 3), StringComparison.Ordinal);
        Assert.Equal([(2, "The page needs its styles"), (3, "The store has more tests"), (4, "The owner asked for small files")], events.OfType<PlanRevised>().Select(static revised => (revised.Version, revised.Reason)));
        TodoAdded styles = Assert.Single(events.OfType<TodoAdded>(), static added => string.Equals(added.Step, "S3", StringComparison.Ordinal));
        Assert.Equal("S3: Write the styles", styles.Text);

        // The check S1 passed is not the check it has now: marking it done is refused until the new one runs.
        Assert.Contains("1) S1's check has not run: run `node --test test/store.test.js test/more.test.js` with shell", Result(model, 7), StringComparison.Ordinal);
        Assert.DoesNotContain(events.OfType<TodoUpdated>(), static updated => updated.Status == TodoStatus.Done);

        // A revision that leaves a step unsound is refused as a submitted plan would be, and nothing changes.
        Assert.Contains("Nothing was changed: the plan as revised would have these problems: 1) S4's check `echo ok` passes whatever the work is", Result(model, 9), StringComparison.Ordinal);
        PlanDocument plan = session.Record.ActiveGoal!.Plan.Accepted!;
        Assert.Equal((4, 3, 1), (session.Record.ActiveGoal.Plan.Version, plan.Steps.Count, plan.Decisions.Count));
        Assert.Contains("plan \"Build the page\" (version 4): 0 of 3 steps done", Tail(model.Requests[9]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_three_failed_runs_of_a_check_the_plan_says_to_stop_and_a_finished_group_says_to_look_back()
    {
        int runs = 0;
        var model = new ReactiveModel(
            _ => Call("submit_plan", Grouped),
            _ => Call("submit_plan", """{"op":"submit","title":"Build the page"}"""),
            _ => Shell("node --test test/store.test.js"),
            _ => Shell("node  --test test/store.test.js"),
            _ => Shell("node --test  test/store.test.js"),
            _ => Shell("node --test test/store.test.js "),
            _ => Call("todo", """{"op":"update","match_text":"S1: Write the store","status":"done"}"""),
            _ => ModelScript.Say("Next."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await PlanStepTests.StartAsync(bench, model, call => ++runs <= 3 ? ScriptedToolHost.RunAsync(call, "pass 2\nfail 1\n", 1) : ScriptedToolHost.RunAsync(call, "pass 3\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        Assert.DoesNotContain("stop:", Tail(model.Requests[4]), StringComparison.Ordinal);
        Assert.Contains("stop: S1's check has failed 3 times since it last passed. Change nothing more until you know why", Tail(model.Requests[5]), StringComparison.Ordinal);
        Assert.DoesNotContain("stop:", Tail(model.Requests[6]), StringComparison.Ordinal);
        Assert.DoesNotContain("group data is done", Tail(model.Requests[6]), StringComparison.Ordinal);
        Assert.Contains("group data is done (S1); S2 begins group page: before it, read again what group page's steps cite of the specification", Tail(model.Requests[7]), StringComparison.Ordinal);
    }

    private static IReadOnlyList<ModelEvent> Shell(string command) => Call("shell", "{\"command\":\"" + command + "\"}");

    private static string Tail(ModelRequest request) => request.Messages.OfType<TailMessage>().Last().Text;
}
