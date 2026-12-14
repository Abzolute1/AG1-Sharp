using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// An accepted plan is worked step by step (2026-12-10): its steps become to-do items in the order they are worked, the tail's
/// <c>&lt;plan&gt;</c> names the step now in whole and the next ones, the harness's continuation names them too, and <c>task_state</c>,
/// whose place the plan takes, is not shown. A goal without a drafted plan keeps <c>task_state</c>.
/// </summary>
public sealed class PlanExecutionTests
{
    private const string Steps =
        """{"op":"add","items":[{"text":"Write the page","produces":["site/index.html"],"check":"node test/page.js","after":["S2"]},{"text":"Write the store","produces":["src/store.js"],"exports":["createStore"],"check":"node --test test/store.test.js","expect":"pass 3"},{"text":"Wire them","produces":["site/app.js"],"check":"node test/app.js","after":["S1","S2"]}]}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_accepted_plan_puts_its_steps_on_the_todo_list_in_the_order_they_are_worked_and_names_the_first()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", """{"op":"submit","title":"Build the page"}"""),
            _ => ModelScript.Say("Starting."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        TodoAdded[] seeded = [.. events.OfType<TodoAdded>()];
        Assert.Equal(["S2", "S1", "S3"], [.. seeded.Select(static added => added.Step)]);
        Assert.Equal(["S2: Write the store", "S1: Write the page", "S3: Wire them"], [.. seeded.Select(static added => added.Text)]);
        Assert.Equal([0, 1, 2], [.. seeded.Select(static added => added.Position)]);
        Assert.True(Index(events, static payload => payload is PlanAccepted) < Index(events, payload => ReferenceEquals(payload, seeded[0])));

        string result = Result(model, 2);
        Assert.Contains("\"items\":3", result, StringComparison.Ordinal);
        Assert.Contains("\"now\":\"S2 Write the store | makes src/store.js | exports createStore | check: node --test test/store.test.js (output contains \\\"pass 3\\\")\"", result, StringComparison.Ordinal);
        Assert.Contains(PlanCalls.HowToWork, result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_tail_names_the_step_now_in_whole_and_the_next_and_moves_on_when_its_item_is_done()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", """{"op":"submit","title":"Build the page"}"""),
            _ => Call("shell", """{"command":"node --test test/store.test.js"}"""),
            _ => Call("todo", """{"op":"update","match_text":"S2: Write the store","status":"done"}"""),
            _ => ModelScript.Say("Next."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await PlanStepTests.StartAsync(bench, model, Passing);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        Assert.Contains(
            "<plan>\nplan \"Build the page\": 0 of 3 steps done\nnow: S2 Write the store | makes src/store.js | exports createStore | check: node --test test/store.test.js (output contains \"pass 3\") | item t1\nthen: S1: Write the page\nthen: S3: Wire them\n</plan>",
            Tail(model.Requests[2]),
            StringComparison.Ordinal);
        Assert.Contains(
            "<plan>\nplan \"Build the page\": 1 of 3 steps done\nnow: S1 Write the page | makes site/index.html | check: node test/page.js | item t2\nthen: S3: Wire them\n</plan>",
            Tail(model.Requests[4]),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Once_a_plan_is_accepted_task_state_is_not_shown_and_a_call_of_it_is_told_where_the_place_is_kept()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", """{"op":"submit","title":"Build the page"}"""),
            _ => ModelScript.Say("Accepted."),
            _ => Call("task_state", """{"op":"set_focus","next_action":"write the store"}"""),
            _ => ModelScript.Say("Working."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        await session.PromptAsync("Go on.", Ct);

        Assert.Contains("task_state", model.Requests[0].Tools.Select(static tool => tool.Name), StringComparer.Ordinal);
        string[] shown = [.. model.Requests[3].Tools.Select(static tool => tool.Name)];
        Assert.DoesNotContain("task_state", shown, StringComparer.Ordinal);
        Assert.Contains("write", shown, StringComparer.Ordinal);
        Assert.Contains("task_state is not offered while the goal works an accepted plan: the <plan> section and the todo list keep your place.", Result(model, 4), StringComparison.Ordinal);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<TaskFocusSet>());

        // A subagent is still told the parent's objective, which no focus states now: the goal's.
        string child = Ag1.Kernel.Subagents.Prompts.First(new Ag1.Kernel.Subagents.TaskCall(SubagentProfile.Explore, "Look", null, null), session.Record);
        Assert.Contains("\nThe parent's objective: Build the page\n", child, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_plan_accepted_within_the_turn_shows_the_tools_of_the_work_from_the_next_request_on_and_the_list_changes_no_more()
    {
        // The trial of candidate fe09a90 (2026-12-11): a plan-first goal works its whole plan in the turn the plan is accepted in, and the
        // model was not shown write and edit there, so it wrote its first file as text that never ran and every file after through shell.
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", """{"op":"submit","title":"Build the page"}"""),
            _ => Call("todo", """{"op":"list"}"""),
            _ => Call("todo", """{"op":"list"}"""),
            _ => ModelScript.Say("Working."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        Assert.Equal(5, model.Requests.Count);
        string[] planning = [.. model.Requests[1].Tools.Select(static tool => tool.Name)];
        Assert.DoesNotContain("write", planning, StringComparer.Ordinal);
        Assert.Contains("task_state", planning, StringComparer.Ordinal);
        string[] working = [.. model.Requests[2].Tools.Select(static tool => tool.Name)];
        Assert.All(["write", "edit", "complete", "web_download", "submit_plan"], tool => Assert.Contains(tool, working, StringComparer.Ordinal));
        Assert.DoesNotContain("task_state", working, StringComparer.Ordinal);
        Assert.All(model.Requests.Skip(3), request => Assert.Equal<string>(working, [.. request.Tools.Select(static tool => tool.Name)]));

        // The head is rewritten once, at the acceptance, and the requests after it extend that one.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ContextRebased rebased = Assert.Single(events.OfType<ContextRebased>(), static rebase => rebase.Reason == RebaseReason.ConfigurationChanged);
        Assert.Equal(3, rebased.Request);
        Assert.Single(events.OfType<TurnStarted>());
    }

    [Fact]
    public async Task A_goal_started_directly_keeps_task_state_and_has_no_plan_section()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Working."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.Direct), Ct);

        Assert.Contains("task_state", model.Requests[0].Tools.Select(static tool => tool.Name), StringComparer.Ordinal);
        Assert.DoesNotContain("<plan>", Tail(model.Requests[0]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_harness_continuation_names_the_step_now_and_the_next_ones()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", """{"op":"submit","title":"Build the page"}"""),
            _ => ModelScript.Say("Accepted."),
            _ => Call("shell", """{"command":"node --test test/store.test.js"}"""),
            _ => Call("todo", """{"op":"update","match_text":"S2: Write the store","status":"done"}"""),
            _ => ModelScript.Say("Paused."),
            _ => ModelScript.Say("Paused."),
            _ => ModelScript.Say("Paused."),
            _ => ModelScript.Say("Paused."),
            _ => ModelScript.Say("Paused."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { ContinueGoals = true };
        await PlanStepTests.StartAsync(bench, model, Passing);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        string first = model.Requests[3].Messages.OfType<UserMessage>().Last().Text;
        Assert.StartsWith(GoalDriver.Marker, first, StringComparison.Ordinal);
        Assert.Contains("\nThe plan: 0 of 3 steps done. The step now is S2 Write the store | makes src/store.js | exports createStore | check: node --test test/store.test.js (output contains \"pass 3\") | item t1; then S1, then S3.", first, StringComparison.Ordinal);
        string second = model.Requests[6].Messages.OfType<UserMessage>().Last().Text;
        Assert.Contains("\nThe plan: 1 of 3 steps done. The step now is S1 Write the page | makes site/index.html | check: node test/page.js | item t2; then S3.", second, StringComparison.Ordinal);
    }

    [Fact]
    public void The_work_order_puts_each_step_after_those_it_names_and_keeps_the_plan_order_otherwise()
    {
        static PlanStep Step(string id, params string[] after) => new(id, "do " + id, ["f" + id + ".js"], [], "node t.js", null, null, after, [], null);
        var plan = new PlanDocument("t", [Step("A", "C"), Step("B"), Step("C", "B"), Step("D"), Step("E", "A", "D")], []);

        Assert.Equal(["B", "C", "A", "D", "E"], [.. PlanProgress.WorkOrder(plan).Select(static step => step.Id)]);
    }

    [Fact]
    public async Task On_a_plan_of_44_steps_the_tail_carries_the_step_now_whole_and_each_open_step_in_one_short_line()
    {
        // Steps as a specification of 3,000 lines gives them: a sentence of 150 characters, two files, a check of a test file.
        string items = string.Join(',', Enumerable.Range(1, 44).Select(static n =>
            $$"""{"text":"{{Sentence(n)}}","produces":["src/part{{n}}.js","test/part{{n}}.test.js"],"check":"node --test test/part{{n}}.test.js","spec":["SPEC.md:{{n * 60}}-{{n * 60 + 40}}"]{{(n > 1 ? $",\"after\":[\"S{n - 1}\"]" : string.Empty)}}}""".Replace("\\\"", "\"", StringComparison.Ordinal)));
        var model = new ReactiveModel(
            _ => Call("submit_plan", "{\"op\":\"add\",\"items\":[" + items + "]}"),
            _ => Call("submit_plan", """{"op":"submit","title":"Build the parts"}"""),
            _ => ModelScript.Say("Starting."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the parts", [], GoalMode.PlanFirst), Ct);

        // Measured 2026-12-10: 197 and 292 estimated tokens, the two 489 a request; with each item's text in the todo list, 2,022.
        string tail = Tail(model.Requests[2]);
        Assert.InRange(Section(tail, "plan").Length / 3, 1, 250);
        Assert.InRange(Section(tail, "todo").Length / 3, 1, 350);
        Assert.Contains("\nt44 [open] step S44\n", Section(tail, "todo"), StringComparison.Ordinal);
        Assert.Contains("| item t1\nthen: S2: ", Section(tail, "plan"), StringComparison.Ordinal);
    }

    private static string Sentence(int n) =>
        ("Implement part " + n + " of the store as the specification describes it, with its parser, its validation of each record, and the errors it reports to callers").PadRight(150, '.')[..150];

    private static string Section(string tail, string name)
    {
        int start = tail.IndexOf("<" + name + ">", StringComparison.Ordinal);
        int end = tail.IndexOf("</" + name + ">", StringComparison.Ordinal);
        return start < 0 ? string.Empty : tail[start..(end + name.Length + 3)];
    }

    private static ValueTask<Ag1.Domain.Tools.ToolHostResult> Passing(Ag1.Testing.Tools.ScriptedCall call) => Ag1.Testing.Tools.ScriptedToolHost.RunAsync(call, "pass 3\n", 0);

    private static string Tail(ModelRequest request) => request.Messages.OfType<TailMessage>().Last().Text;
}
