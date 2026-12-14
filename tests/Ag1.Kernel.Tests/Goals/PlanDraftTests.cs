using System.Globalization;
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
/// A plan drafted in the journal while the model reads (2026-12-10): several steps in one call, as <c>todo</c> takes items; a call
/// that cannot be applied whole changes nothing and names each wrong member; a submission is checked first, and one refusal names
/// every problem; the specification must be read whole first; the draft stays in view in the tail's <c>&lt;plan&gt;</c>; and the tools
/// that cannot be used while planning are not shown.
/// </summary>
public sealed class PlanDraftTests
{
    private const int SpecLines = 300;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Several_steps_are_added_in_one_call_then_updated_and_cancelled_each_change_recorded_whole_and_nobody_asked()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", """{"op":"add","items":[{"text":"Write the store","produces":["src/store.js"],"check":"node --test test/store.test.js"},{"text":"Write the page","produces":["site/index.html"],"after":["S1"]}]}"""),
            _ => Call("submit_plan", """{"op":"update","id":"S2","check":"node test/page.js","group":"page"}"""),
            _ => Call("submit_plan", """{"op":"add","text":"Spare step","produces":["x.txt"],"check":"node x.js"}"""),
            _ => Call("submit_plan", """{"op":"cancel","id":"S3"}"""),
            _ => Call("submit_plan", """{"op":"decide","text":"Dates are ISO strings"}"""),
            _ => Call("submit_plan", """{"op":"list"}"""),
            _ => ModelScript.Say("Drafted."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal(5, events.OfType<PlanDrafted>().Count());
        Assert.Equal(6, events.OfType<OpProposed>().Count(static proposed => proposed.Kind is PlanCalls.DraftKind));
        Assert.Contains("\"changed\":[\"S1\",\"S2\"]", Result(model, 1), StringComparison.Ordinal);

        PlanDocument draft = session.Record.ActiveGoal!.Plan.Draft;
        Assert.Equal(["S1", "S2"], [.. draft.Steps.Select(static step => step.Id)]);
        Assert.Equal(("node test/page.js", "page"), (draft.Steps[1].Check, draft.Steps[1].Group));
        Assert.Equal(["S1"], draft.Steps[1].After);
        Assert.Equal("Dates are ISO strings", Assert.Single(draft.Decisions).Text);

        // op list shows the whole draft.
        Assert.Contains("\"text\":\"Write the store\"", Result(model, 6), StringComparison.Ordinal);
        Assert.Contains("\"id\":\"D1\"", Result(model, 6), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_call_that_cannot_be_applied_whole_changes_nothing_and_names_every_wrong_member_with_what_it_takes()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", """{"op":"add","items":[{"text":"Good","produces":["a.js"]},{"produces":["b.js"]},{"text":"Bad place","spec":["SPEC.md"]},{"text":"Bad list","produces":[""]}]}"""),
            _ => Call("submit_plan", """{"op":"update","id":"S9","text":"No such step"}"""),
            _ => ModelScript.Say("Fixing."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build it", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<PlanDrafted>());
        string first = Result(model, 1);
        Assert.Contains("Nothing was changed. Fix these and send the call again: ", first, StringComparison.Ordinal);
        Assert.Contains("$/items/1/text: a step needs text, 1 to 400 characters, saying what it is", first, StringComparison.Ordinal);
        Assert.Contains("$/items/2/spec/0: 'SPEC.md' is not FILE:first-last or FILE:line, such as SPEC.md:165-224", first, StringComparison.Ordinal);
        Assert.Contains("$/items/3/produces: produces is a list of at most 20 texts, each 1 to 300 characters", first, StringComparison.Ordinal);
        Assert.Contains("$/id: the plan has no step S9; it has none yet", Result(model, 2), StringComparison.Ordinal);
        Assert.Equal(2, events.OfType<OpProposed>().Count(static proposed => proposed.Kind is PlanCalls.RefusedKind));
    }

    [Fact]
    public async Task The_model_is_told_a_steps_length_limit_and_a_step_over_it_is_refused_with_its_length()
    {
        string tooLong = new('x', PlanEdits.MaxText + 23);
        var model = new ReactiveModel(
            _ => Call("submit_plan", $$"""{"op":"add","text":"{{tooLong}}","produces":["a.js"]}"""),
            _ => ModelScript.Say("Shortening."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build it", [], GoalMode.PlanFirst), Ct);

        string description = model.Requests[0].Tools.Single(static tool => string.Equals(tool.Name, "submit_plan", StringComparison.Ordinal)).Description;
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"text: at most {PlanEdits.MaxText} characters"), description, StringComparison.Ordinal);
        Assert.Contains("$/text: a step needs text, 1 to 400 characters, saying what it is; this one is 423: shorten it", Result(model, 1), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_submission_with_problems_is_refused_once_naming_all_of_them_and_nobody_is_asked()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", """{"op":"add","items":[{"text":"Nothing made","check":"node a.js"},{"text":"No check","produces":["a.js"]},{"text":"Says ok","produces":["b.js"],"check":"echo ok"},{"text":"Hides failure","produces":["c.js"],"check":"node c.js || true"},{"id":"P","text":"Loops","produces":["d.js"],"check":"node d.js","after":["Q"]},{"id":"Q","text":"Loops back","produces":["e.js"],"check":"node e.js","after":["P","S99"]},{"text":"Too much","produces":["1.js","2.js","3.js","4.js","5.js","6.js","7.js"],"check":"node 1.js"}]}"""),
            _ => Call("submit_plan", """{"op":"submit"}"""),
            _ => ModelScript.Say("Fixing."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build site/app.js and site/index.html", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(bench.Presenter.Shown);
        Assert.Empty(events.OfType<GoalPlanSubmitted>());
        string refusal = Result(model, 2);
        Assert.Contains("The plan was not submitted; nothing was put to the user. Fix these with op add or op update, then send op submit again: 1) $/title: op submit needs title", refusal, StringComparison.Ordinal);
        Assert.Contains("S1 produces nothing (give produces: the files it makes or changes)", refusal, StringComparison.Ordinal);
        Assert.Contains("S2 has no check (give check: a shell command that exits 0 when the step is done", refusal, StringComparison.Ordinal);
        Assert.Contains("S3's check `echo ok` passes whatever the work is", refusal, StringComparison.Ordinal);
        Assert.Contains("S4's check `node c.js || true` passes whatever the work is", refusal, StringComparison.Ordinal);
        Assert.Contains("Q is after S99, which is no step", refusal, StringComparison.Ordinal);
        Assert.Contains("P and Q are each after the other", refusal, StringComparison.Ordinal);
        Assert.Contains("S5 produces 7 files; a step produces at most 6: split it", refusal, StringComparison.Ordinal);
        Assert.Contains("site/app.js is named by the goal and produced by no step", refusal, StringComparison.Ordinal);
        Assert.Contains("site/index.html is named by the goal and produced by no step", refusal, StringComparison.Ordinal);
        Assert.Single(events.OfType<OpProposed>(), static proposed => proposed.Kind is PlanSubmission.NamedKind);
    }

    [Fact]
    public async Task A_plan_is_submitted_only_once_the_specification_is_read_whole_and_its_steps_cite_lines_it_has()
    {
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"SPEC.md","offset":1,"limit":100}"""),
            _ => Call("submit_plan", """{"op":"add","items":[{"text":"The store","produces":["src/store.js"],"exports":["createStore"],"check":"node --test","spec":["SPEC.md:10-12"]},{"text":"The rest","produces":["src/rest.js"],"check":"node rest.js","spec":["SPEC.md:290-310"]}]}"""),
            _ => Call("submit_plan", """{"op":"submit","title":"Build it"}"""),
            _ => Call("read", """{"path":"SPEC.md","offset":101,"limit":200}"""),
            _ => Call("submit_plan", """{"op":"update","items":[{"id":"S1","spec":["SPEC.md:50-52"]},{"id":"S2","spec":["SPEC.md:290-300"]}]}"""),
            _ => Call("submit_plan", """{"op":"submit","title":"Build it"}"""),
            _ => ModelScript.Say("Waiting."));
        await using KernelBench bench = await SpecBenchAsync(model);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build what SPEC.md says", [], GoalMode.PlanFirst, Specs: ["SPEC.md"]), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(new GoalSpecFile("SPEC.md", new string('a', 64), SpecLines), Assert.Single(Assert.Single(events.OfType<GoalStarted>()).Specs!));
        Assert.Single(events.OfType<OpProposed>(), static proposed => proposed.Kind is SpecFiles.Kind);

        string refusal = Result(model, 3);
        Assert.Contains("SPEC.md lines 101-300 have not been read in this goal; read them first", refusal, StringComparison.Ordinal);
        Assert.Contains("S2 cites SPEC.md:290-310, but SPEC.md has 300 lines", refusal, StringComparison.Ordinal);
        Assert.Contains("S1 exports 'createStore', which SPEC.md:10-12 does not contain", refusal, StringComparison.Ordinal);

        // Read whole, and with lines that say what the step exports, the plan goes to the user.
        Assert.Single(events.OfType<GoalPlanSubmitted>());
        Assert.Single(events.OfType<PlanAccepted>());
    }

    [Fact]
    public async Task The_tail_shows_how_to_draft_how_much_of_the_specification_is_read_and_the_draft_one_line_a_step()
    {
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"SPEC.md","offset":1,"limit":120}"""),
            _ => Call("submit_plan", """{"op":"add","text":"The store","produces":["src/store.js"],"after":[],"group":"core","spec":["SPEC.md:1-3"]}"""),
            _ => ModelScript.Say("Reading on."));
        await using KernelBench bench = await SpecBenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build what SPEC.md says", [], GoalMode.PlanFirst, Specs: ["SPEC.md"]), Ct);

        string first = Tail(model.Requests[0]);
        Assert.Contains("<plan>\n" + PlanTail.Drafting + "\nspec SPEC.md: 0 of 300 lines read; still to read: 1-300\ndraft: no steps yet\n</plan>", first, StringComparison.Ordinal);
        string last = Tail(model.Requests[2]);
        Assert.Contains("spec SPEC.md: 120 of 300 lines read; still to read: 121-300\ndraft: 1 steps\nS1 [core] The store | makes src/store.js | no check yet\n</plan>", last, StringComparison.Ordinal);
    }

    [Fact]
    public async Task While_a_goal_is_planned_write_edit_and_complete_are_not_shown_and_a_call_of_one_is_refused_with_what_to_do()
    {
        var model = new ReactiveModel(
            _ => Call("write", """{"path":"notes.txt","content":"x","expectedSha256":"absent"}"""),
            _ => ModelScript.Say("Planning."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Tidy the notes", [], GoalMode.PlanFirst), Ct);

        string[] shown = [.. model.Requests[0].Tools.Select(static tool => tool.Name)];
        Assert.DoesNotContain("write", shown, StringComparer.Ordinal);
        Assert.DoesNotContain("edit", shown, StringComparer.Ordinal);
        Assert.DoesNotContain("complete", shown, StringComparer.Ordinal);
        Assert.Contains("submit_plan", shown, StringComparer.Ordinal);
        Assert.Contains("write is offered once the user accepts the plan; nothing changes the workspace while the goal is planned. Draft the plan with submit_plan, then send op submit.", Result(model, 1), StringComparison.Ordinal);
        Assert.False(bench.Tools.Files.ContainsKey("notes.txt"));
    }

    /// <summary>A bench whose <c>read</c> answers as the real tool does for a 300-line SPEC.md: numbered lines, the file's digest; line 50 names <c>createStore</c>.</summary>
    private static async Task<KernelBench> SpecBenchAsync(ReactiveModel model)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.On("read", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, SpecRead(call))));
        return bench;
    }

    private static string SpecRead(ScriptedCall call)
    {
        int first = call.Arguments.TryGetProperty("offset", out System.Text.Json.JsonElement offset) ? offset.GetInt32() : 1;
        int limit = call.Arguments.TryGetProperty("limit", out System.Text.Json.JsonElement asked) ? asked.GetInt32() : 2000;
        int last = Math.Min(SpecLines, first + limit - 1);
        string text = string.Concat(Enumerable.Range(first, last - first + 1).Select(static line =>
            string.Create(CultureInfo.InvariantCulture, $"{line,6}\\t{(line == 51 ? "export function createStore(path)" : "rule " + line)}\\n")));
        string next = last < SpecLines ? (last + 1).ToString(CultureInfo.InvariantCulture) : "null";
        return $$"""{"path":"SPEC.md","sha256":"{{new string('a', 64)}}","bytes":9000,"firstLine":{{first}},"lineCount":{{last - first + 1}},"totalLines":{{SpecLines}},"truncated":false,"nextOffset":{{next}},"text":"{{text}}"}""";
    }

    private static string Tail(ModelRequest request) => request.Messages.OfType<TailMessage>().Last().Text;
}
