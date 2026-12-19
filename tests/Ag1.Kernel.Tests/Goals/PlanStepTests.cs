using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Containment;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// The gate on an accepted plan's steps (2026-12-10): a shell command that is a step's check records how the step stands, with its
/// files' digests; a step's item is done only on a pass, with its files as the check found them and exporting what the step names; a
/// step is cancelled only through the plan, with a reason; and the goal completes only once no step is open.
/// </summary>
public sealed class PlanStepTests
{
    private const string Store = "export function createStore(path) { return { path }; }\n";

    private const string Steps =
        """{"op":"add","items":[{"text":"Write the store","produces":["src/store.js"],"exports":["createStore"],"check":"node --test test/store.test.js","expect":"pass 3"},{"text":"Write the page","produces":["site/index.html"],"check":"node test/page.js","after":["S1"]}]}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ToolHostEnvironment WithShell => new(
        [ContainmentTier.ReadOnly, ContainmentTier.Write],
        [new InterpreterIdentity("powershell", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", Sha256Digest.Compute("powershell"u8), VolumeSerial: 1, FileId: "00000000000000000000000000000001", Size: 10), Pin("dotnet.exe")]);

    [Fact]
    public async Task A_step_with_no_exit_code_is_recorded_as_failed_and_can_be_retried()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            [
                .. Accept(),
                _ => Shell("node --test test/store.test.js"),
                _ => Shell("node --test test/store.test.js"),
                _ => ModelScript.Say("Next."),
            ]);
        int runs = 0;
        await StartAsync(bench, model, call => ++runs == 1
            ? ValueTask.FromResult(ScriptedToolHost.Succeeded(call, """{"exitCode":null,"timedOut":true}"""))
            : ScriptedToolHost.RunAsync(call, "pass 3\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        Assert.Equal([false, true], (await bench.EventsAsync(session.SessionId)).OfType<PlanStepChecked>().Select(static check => check.Passed));
    }

    [Fact]
    public async Task A_step_is_done_only_once_its_own_check_passed_with_the_expected_output_and_its_files_as_the_check_found_them()
    {
        KernelBench bench = await KernelBench.CreateAsync();
        await using KernelBench owned = bench;
        var model = new ReactiveModel(
            [
                .. Accept(),
                _ => Call("todo", Done("S1")),
                _ => Shell("node --test test/store.test.js"),
                _ => Call("todo", Done("S1")),
                _ => Shell("node  --test   test/store.test.js "),
                _ =>
                {
                    bench.Tools.Files["src/store.js"] = Store + "// changed\n";
                    return Call("todo", Done("S1"));
                },
                _ => Shell("node --test test/store.test.js"),
                _ => Call("todo", Done("S1")),
                _ => ModelScript.Say("Next."),
            ]);
        int runs = 0;
        await StartAsync(bench, model, call => ++runs == 1 ? ScriptedToolHost.RunAsync(call, "pass 2\nfail 1\n", 1) : ScriptedToolHost.RunAsync(call, "tests 3\npass 3\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        PlanStepChecked[] checks = [.. events.OfType<PlanStepChecked>()];
        Assert.Equal([false, true, true], [.. checks.Select(static check => check.Passed)]);
        Assert.All(checks, static check => Assert.Equal("S1", check.Step));
        Assert.Equal(ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(Store)), Assert.Single(checks[1].Products).Sha256);
        Assert.Contains("1) S1's check has not run: run `node --test test/store.test.js` with shell as the whole command, not as part of a longer one; the step is done once it passes", Result(model, 3), StringComparison.Ordinal);
        Assert.Contains("1) S1's check failed when it last ran (it passes on exit 0 with \"pass 3\" in its output): fix what it found", Result(model, 5), StringComparison.Ordinal);
        Assert.Contains("1) src/store.js changed after S1's check passed: run `node --test test/store.test.js` again", Result(model, 7), StringComparison.Ordinal);
        Assert.Single(events.OfType<TodoUpdated>(), static updated => updated.Status == TodoStatus.Done);
        Assert.Contains("1 of 2 steps done", Tail(model.Requests[9]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_step_closed_twice_before_its_check_ran_is_closed_once_the_check_passed_and_not_blocked_as_a_repetition()
    {
        // The trial of candidate fe09a90 (2026-12-11): the same todo call was refused twice since the step's check had not run; the
        // check then ran and passed, which changes no file, and the guard blocked the third call as one whose result would not change.
        var model = new ReactiveModel(
            [
                .. Accept(),
                _ => Call("todo", Done("S1")),
                _ => Call("todo", Done("S1")),
                _ => Shell("node --test test/store.test.js"),
                _ => Call("todo", Done("S1")),
                _ => ModelScript.Say("Next."),
            ]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        await StartAsync(bench, model, static call => ScriptedToolHost.RunAsync(call, "tests 3\npass 3\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<GuardBlocked>());
        Assert.Single(events.OfType<TodoUpdated>(), static updated => updated.Status == TodoStatus.Done);
        Assert.DoesNotContain(events, static payload => payload is GoalStalled);
    }

    [Fact]
    public async Task The_same_refused_todo_call_with_no_check_run_between_is_still_blocked_as_a_repetition()
    {
        var model = new ReactiveModel(
            [
                .. Accept(),
                _ => Call("todo", Done("S1")),
                _ => Call("todo", Done("S1")),
                _ => Call("todo", Done("S1")),
                _ => ModelScript.Say("Next."),
            ]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        await StartAsync(bench, model, static call => ScriptedToolHost.RunAsync(call, "pass 3\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GuardBlocked>(), static blocked => string.Equals(blocked.Tool, "todo", StringComparison.Ordinal));
        Assert.Contains("(AG1-GRD-001)", Result(model, 5), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_check_that_passed_before_the_steps_files_existed_does_not_close_the_step_once_they_exist()
    {
        // One run of a check that every step names records a pass for each (the trial of candidate fe09a90, 2026-12-11), also for steps whose
        // files do not exist yet. Such a pass counts only for the files as they were then: none. The step closes once its check passes again.
        KernelBench bench = await KernelBench.CreateAsync();
        await using KernelBench owned = bench;
        var model = new ReactiveModel(
            [
                .. Accept(),
                _ => Shell("node test/page.js"),
                _ =>
                {
                    bench.Tools.Files["site/index.html"] = "<html></html>\n";
                    return Call("todo", Done("S2"));
                },
                _ => Shell("node test/page.js"),
                _ => Call("todo", Done("S2")),
                _ => ModelScript.Say("Next."),
            ]);
        await StartAsync(bench, model, static call => ScriptedToolHost.RunAsync(call, "ok\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        PlanStepChecked[] checks = [.. events.OfType<PlanStepChecked>()];
        Assert.Equal([true, true], [.. checks.Select(static check => check.Passed)]);
        Assert.Null(Assert.Single(checks[0].Products).Sha256);
        Assert.Contains("1) site/index.html changed after S2's check passed: run `node test/page.js` again", Result(model, 4), StringComparison.Ordinal);
        Assert.Single(events.OfType<TodoUpdated>(), static updated => updated.Status == TodoStatus.Done);
    }

    [Fact]
    public async Task A_run_of_a_check_that_steps_share_is_recorded_for_the_steps_not_yet_done_and_not_again_for_a_done_one()
    {
        // The model check of 57d39aa (2026-12-11): every run of the check sixteen steps shared was recorded for each of them, done or not,
        // 256 records in twelve minutes. A done step's record is read by nothing; a step taken up again is checked again.
        const string Shared =
            """{"op":"add","items":[{"text":"Write the store","produces":["src/store.js"],"exports":["createStore"],"check":"npm test"},{"text":"Write the page","produces":["site/index.html"],"check":"npm test","after":["S1"]}]}""";
        var model = new ReactiveModel(
            [
                _ => Call("submit_plan", Shared),
                _ => Call("submit_plan", """{"op":"submit","title":"Build the page"}"""),
                _ => Shell("npm test"),
                _ => Call("todo", Done("S1")),
                _ => Shell("npm test"),
                _ => ModelScript.Say("Next."),
            ]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        await StartAsync(bench, model, static call => ScriptedToolHost.RunAsync(call, "pass\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<TodoUpdated>(), static updated => updated.Status == TodoStatus.Done);
        Assert.Equal(["S1", "S2", "S2"], [.. events.OfType<PlanStepChecked>().Select(static check => check.Step)]);
    }

    [Fact]
    public async Task A_check_run_inside_a_longer_command_is_told_in_its_result_that_it_did_not_count_and_the_refusal_says_how_to_run_it()
    {
        // The city-game run of 2026-12-11: told "src/sim/peds.mjs changed after p4's check passed: run `npm test` again", the model ran
        // `npm test 2>&1 | Select-Object -Last 3`, was refused again in the same words, then ran the check tool, and the goal stalled.
        KernelBench bench = await KernelBench.CreateAsync();
        await using KernelBench owned = bench;
        var model = new ReactiveModel(
            [
                .. Accept(),
                _ => Shell("node --test test/store.test.js"),
                _ =>
                {
                    bench.Tools.Files["src/store.js"] = Store + "// changed\n";
                    return Call("todo", Done("S1"));
                },
                _ => Shell("node --test test/store.test.js 2>&1 | Select-Object -Last 3"),
                _ => Call("todo", Done("S1")),
                _ => Shell("node --test test/store.test.js"),
                _ => Call("todo", Done("S1")),
                _ => ModelScript.Say("Next."),
            ]);
        await StartAsync(bench, model, static call => ScriptedToolHost.RunAsync(call, "tests 3\npass 3\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        const string Refused = "1) src/store.js changed after S1's check passed: run `node --test test/store.test.js` again with shell as the whole command, not as part of a longer one; a check tool call does not count for a step.";
        Assert.Contains(Refused, Result(model, 4), StringComparison.Ordinal);
        Assert.Contains(
            "note: this command holds `node --test test/store.test.js`, the check of S1, as a part of a longer command, so it did not count as that step's check. Run `node --test test/store.test.js` with shell as the whole command, not as part of a longer one; a step is done once its check passes so.",
            Result(model, 5),
            StringComparison.Ordinal);
        Assert.Contains(Refused, Result(model, 6), StringComparison.Ordinal);
        Assert.DoesNotContain("note: this command holds", Result(model, 7), StringComparison.Ordinal);
        Assert.Equal(2, events.OfType<PlanStepChecked>().Count());
        Assert.Single(events.OfType<TodoUpdated>(), static updated => updated.Status == TodoStatus.Done);
        Assert.Empty(events.OfType<GuardBlocked>());
    }

    [Fact]
    public async Task A_check_that_has_not_run_says_that_a_check_tool_call_does_not_count_for_a_step()
    {
        var model = new ReactiveModel([.. Accept(), _ => Call("todo", Done("S1")), _ => ModelScript.Say("Next.")]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        await StartAsync(bench, model, static call => ScriptedToolHost.RunAsync(call, "pass 3\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        Assert.Contains("1) S1's check has not run: run `node --test test/store.test.js` with shell as the whole command, not as part of a longer one; the step is done once it passes; a check tool call does not count for a step.", Result(model, 3), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_done_step_or_another_command_gives_a_shell_result_no_note()
    {
        // The note is for an open step's check only: once S1 is done, a longer command that holds its check is the model's own business.
        var model = new ReactiveModel(
            [
                .. Accept(),
                _ => Shell("node --test test/store.test.js"),
                _ => Call("todo", Done("S1")),
                _ => Shell("node --test test/store.test.js | Select-Object -Last 1"),
                _ => Shell("node --test test/store.test.jsx"),
                _ => ModelScript.Say("Next."),
            ]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        await StartAsync(bench, model, static call => ScriptedToolHost.RunAsync(call, "pass 3\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TodoUpdated>(), static updated => updated.Status == TodoStatus.Done);
        Assert.DoesNotContain("note: this command holds", Result(model, 5), StringComparison.Ordinal);
        Assert.DoesNotContain("note: this command holds", Result(model, 6), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("npm test", "npm test 2>&1 | Select-Object -Last 3", true)]
    [InlineData("npm test", "npm test > out.txt", true)]
    [InlineData("npm test", "cd app; npm test", true)]
    [InlineData("npm test", "(npm test)", true)]
    [InlineData("npm test", "npm test -- --watch=false", true)]
    [InlineData("npm test", "npm  test", false)]
    [InlineData("npm test", " npm test ", false)]
    [InlineData("npm test", "pnpm test", false)]
    [InlineData("npm test", "npm tests", false)]
    [InlineData("npm test", "npm test:unit", false)]
    [InlineData("npm test", "npm run build", false)]
    [InlineData("node --test test/a.js", "node --test test/a.js.bak", false)]
    public void A_command_holds_a_check_when_the_check_stands_in_it_on_its_own_words_and_is_not_the_whole(string check, string command, bool within) =>
        Assert.Equal(within, StepChecks.Within(check, command));

    [Fact]
    public async Task A_step_whose_files_do_not_export_the_names_it_gives_is_not_done()
    {
        KernelBench bench = await KernelBench.CreateAsync();
        await using KernelBench owned = bench;
        var model = new ReactiveModel(
            [
                .. Accept(),
                _ =>
                {
                    bench.Tools.Files["src/store.js"] = "function createStore(path) { return { path }; }\n";
                    return Shell("node --test test/store.test.js");
                },
                _ => Call("todo", Done("S1")),
                _ =>
                {
                    bench.Tools.Files["src/store.js"] = "function createStore(path) { return { path }; }\nmodule.exports = { createStore };\n";
                    return Shell("node --test test/store.test.js");
                },
                _ => Call("todo", Done("S1")),
                _ => ModelScript.Say("Next."),
            ]);
        await StartAsync(bench, model, static call => ScriptedToolHost.RunAsync(call, "pass 3\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        Assert.Contains("1) S1's files do not export createStore, which the step names: export it as the specification says.", Result(model, 4), StringComparison.Ordinal);
        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TodoUpdated>(), static updated => updated.Status == TodoStatus.Done);
    }

    [Fact]
    public async Task A_step_is_cancelled_only_through_the_plan_with_a_reason_and_the_goal_completes_only_once_none_is_open()
    {
        KernelBench bench = await KernelBench.CreateAsync();
        await using KernelBench owned = bench;
        var model = new ReactiveModel(
            [
                .. Accept(),
                _ => Call("complete", """{"summary":"Built.","evidence":[]}"""),
                _ => Call("todo", """{"op":"update","match_text":"S2: Write the page","status":"cancelled"}"""),
                _ => Call("submit_plan", """{"op":"cancel","id":"S2"}"""),
                _ => Call("submit_plan", """{"op":"cancel","id":"S2","reason":"The page already exists in site/"}"""),
                _ => Shell("node --test test/store.test.js"),
                _ => Call("todo", Done("S1")),
                _ => Call("submit_plan", """{"op":"cancel","id":"S1","reason":"Not needed after all"}"""),
                _ => Call("complete", """{"summary":"Built.","evidence":[]}"""),
                _ => ModelScript.Say("Done."),
            ]);
        await StartAsync(bench, model, static call => ScriptedToolHost.RunAsync(call, "pass 3\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Contains("The plan has steps that are not done: S1, S2. Nothing was committed", Result(model, 3), StringComparison.Ordinal);
        Assert.Contains("1) S2 is a step of the accepted plan: cancel it with submit_plan op cancel, id S2 and a reason, which the user sees.", Result(model, 4), StringComparison.Ordinal);
        Assert.Contains("$/reason: the plan is accepted, so op cancel needs reason", Result(model, 5), StringComparison.Ordinal);

        PlanRevised revised = Assert.Single(events.OfType<PlanRevised>());
        Assert.Equal((2, "The page already exists in site/"), (revised.Version, revised.Reason));
        Assert.Equal("The page already exists in site/", session.Record.ActiveGoal!.Plan.Accepted!.Step("S2")!.Cancelled);
        Assert.Contains("plan \"Build the page\" (version 2): 0 of 1 steps done, 1 cancelled", Tail(model.Requests[6]), StringComparison.Ordinal);
        Assert.Contains("Nothing was changed: S1 is done, and a done step stays done.", Result(model, 9), StringComparison.Ordinal);
        Assert.Single(events.OfType<GoalCommitting>());
    }

    [Fact]
    public async Task While_a_goal_works_an_accepted_plan_submit_plan_is_shown_and_lists_the_plan()
    {
        var model = new ReactiveModel([.. Accept(), _ => Call("submit_plan", """{"op":"list"}"""), _ => ModelScript.Say("Next."), _ => ModelScript.Say("Going on.")]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        await StartAsync(bench, model, static call => ScriptedToolHost.RunAsync(call, "pass 3\n", 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst), Ct);
        await session.PromptAsync("Go on.", Ct);

        Assert.Contains("\"text\":\"Write the store\"", Result(model, 3), StringComparison.Ordinal);
        Assert.Contains("submit_plan", model.Requests[4].Tools.Select(static tool => tool.Name), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("export function createStore(path) {}", true)]
    [InlineData("export async function createStore() {}", true)]
    [InlineData("export const createStore = () => 1;", true)]
    [InlineData("export default class createStore {}", true)]
    [InlineData("export type createStore = string;", true)]
    [InlineData("function a() {}\nexport { a as createStore, b };", true)]
    [InlineData("export {\n  createStore,\n  other\n};", true)]
    [InlineData("exports.createStore = function () {};", true)]
    [InlineData("module.exports = { other, createStore };", true)]
    [InlineData("export * from './store.js';", true)]
    [InlineData("function createStore() {}", false)]
    [InlineData("export function createStoreFactory() {}", false)]
    [InlineData("export const store = createStore();", false)]
    public void The_export_scan_finds_the_ways_a_module_exports_a_name(string text, bool exports) =>
        Assert.Equal(exports, ExportScan.Exports(text, "createStore"));

    /// <summary>The model's first three requests: drafts the steps, submits the plan, and the owner accepts it.</summary>
    private static Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>[] Accept() =>
    [
        _ => Call("submit_plan", Steps),
        _ => Call("submit_plan", """{"op":"submit","title":"Build the page"}"""),
    ];

    /// <summary>An autonomous bench whose shell answers with <paramref name="shell"/>, whose src/store.js exports createStore, and whose owner accepts.</summary>
    internal static async Task StartAsync(KernelBench bench, ReactiveModel model, Func<ScriptedCall, ValueTask<ToolHostResult>> shell)
    {
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Environment = WithShell;
        bench.Tools.On("shell", shell);
        bench.Tools.Files["src/store.js"] = Store;
        bench.Presenter.Approve();
    }

    private static IReadOnlyList<ModelEvent> Shell(string command) => Call("shell", "{\"command\":\"" + command + "\"}");

    private static string Done(string step) => "{\"op\":\"update\",\"match_text\":\"" + step + (string.Equals(step, "S1", StringComparison.Ordinal) ? ": Write the store" : ": Write the page") + "\",\"status\":\"done\"}";

    private static string Tail(ModelRequest request) => request.Messages.OfType<TailMessage>().Last().Text;
}
