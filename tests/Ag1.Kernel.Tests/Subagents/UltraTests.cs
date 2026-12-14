using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers;
using Ag1.Domain.Tools;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Subagents.ParallelSubagentTests;

namespace Ag1.Kernel.Tests.Subagents;

/// <summary>
/// An Ultra turn (parallel subagents of 2026-12-03): the Kernel holds it to its steps. Scouts map the task, and nothing else runs
/// then; the plan's work items are built in parallel within their claims while the parent changes nothing itself; each finished
/// item is checked by a fresh checker, and one that fails goes back to a new builder; the parent then integrates and is told which
/// items were verified. A self-hosted model never runs one.
/// </summary>
public sealed class UltraTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Implement(string prompt, string claim) => "{\"profile\":\"implement\",\"prompt\":\"" + prompt + "\",\"claims\":[\"" + claim + "\"]}";

    private static string Write(string path) => "{\"path\":\"" + path + "\",\"content\":\"hello\",\"expectedSha256\":\"absent\"}";

    private static async Task<KernelBench> UltraBenchAsync(RoutedModel model, UltraObserver observer, bool selfHosted = false)
    {
        KernelBench bench = await BenchAsync(model, agents: 2);
        bench.Options = bench.Options with { Ultra = true, Provider = selfHosted ? ProviderProfile.LocalDefault : ProviderProfile.AnthropicDefault };
        bench.Observer = observer;
        bench.Tools.Environment = CheckBench.Environment("dotnet.exe");
        bench.Tools.Files["App.csproj"] = "<Project />";
        return bench;
    }

    [Fact]
    public async Task The_steps_run_in_order_and_an_item_that_fails_its_check_is_built_again_and_then_verified()
    {
        var outcomes = new Queue<Func<ScriptedCall, ValueTask<ToolHostResult>>>(
        [
            static call => ScriptedToolHost.RunAsync(call, "Passed!\n", exitCode: 0),
            static call => ScriptedToolHost.RunAsync(call, "1 test failed\n", exitCode: 1),
            static call => ScriptedToolHost.RunAsync(call, "Passed!\n", exitCode: 0),
        ]);
        RoutedModel model = new RoutedModel()
            .Route(
                "Add the greeting feature.",
                _ => Tasks(Explore("scout layout"), Explore("scout tests")),
                _ => Tasks(Implement("build item one", "src/one.txt"), Implement("build item two", "src/two.txt")),
                _ => ModelScript.Say("Both items are in, and both were verified."))
            .Route("scout layout", _ => ModelScript.Say("The code is in src."))
            .Route("scout tests", _ => ModelScript.Say("The tests run with dotnet."))
            .Route("build item one", _ => CheckBench.Call("write", Write("src/one.txt")), _ => ModelScript.Say("one built"))
            .Route("build item two", _ => CheckBench.Call("write", Write("src/two.txt")), _ => ModelScript.Say("two built"))
            .Route("The work item 1,", _ => CheckBench.Call("check", """{"kind":"test"}"""), _ => ModelScript.Say("VERDICT: pass\nOne is right."))
            .Route(
                "The work item 2,",
                _ => CheckBench.Call("check", """{"kind":"test"}"""),
                _ => ModelScript.Say("VERDICT: fail\nsrc/two.txt does not greet."),
                _ => CheckBench.Call("check", """{"kind":"test"}"""),
                _ => ModelScript.Say("VERDICT: pass\nTwo is right now."))
            .Route("An independent check of the last attempt", _ => ModelScript.Say("two fixed"));
        var observer = new UltraObserver();
        await using KernelBench bench = await UltraBenchAsync(model, observer);
        bench.Tools.On("check", call => outcomes.Dequeue()(call));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult turn = await session.PromptAsync("Add the greeting feature.", Ct);

        Assert.Equal((TurnOutcome.EndTurn, "Both items are in, and both were verified."), (turn.Outcome, turn.FinalText));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        SubagentSpawned[] spawned = [.. events.OfType<SubagentSpawned>()];
        Assert.Equal(
            [("scout", null), ("scout", null), ("build", 1), ("build", 2), ("verify", 1), ("verify", 2), ("build", 2), ("verify", 2)],
            spawned.Select(static child => (child.Role, child.Item)));
        Assert.Equal(8, events.OfType<SubagentCompleted>().Count());

        // The checker saw none of the builder's reasoning: its prompt is the plan's item, and its tools change nothing.
        string checker = string.Concat(model.Of("The work item 2,")[0].Messages.OfType<UserMessage>().Select(static message => message.Text));
        Assert.Contains("build item two", checker, StringComparison.Ordinal);
        Assert.DoesNotContain("two built", checker, StringComparison.Ordinal);
        Assert.DoesNotContain(model.Of("The work item 2,")[0].Tools, static tool => tool.Name is "write" or "edit" or "shell");
        string rebuild = string.Concat(model.Of("An independent check of the last attempt")[0].Messages.OfType<UserMessage>().Select(static message => message.Text));
        Assert.Contains("src/two.txt does not greet.", rebuild, StringComparison.Ordinal);

        // The parent is told each step in the tail, and at the end where each item stands.
        IReadOnlyList<ModelRequest> parent = model.Of("Add the greeting feature.");
        Assert.Contains("ultra step 1 of 3, scout", parent[0].Tail(), StringComparison.Ordinal);
        Assert.Contains("ultra step 2 of 3, plan and build", parent[1].Tail(), StringComparison.Ordinal);
        Assert.Contains("ultra step 3 of 3, integrate", parent[2].Tail(), StringComparison.Ordinal);
        Assert.Contains("item 1 (src/one.txt): verified", parent[2].Tail(), StringComparison.Ordinal);
        Assert.Contains("item 2 (src/two.txt): verified", parent[2].Tail(), StringComparison.Ordinal);

        // The person follows one account, in step order, told first roughly how many agents it takes.
        string[] phases = [.. observer.Notices.Select(static notice => notice.Phase).Distinct(StringComparer.Ordinal)];
        Assert.Equal([UltraPhases.Scout, UltraPhases.Plan, UltraPhases.Build, UltraPhases.Verify, UltraPhases.Integrate], phases);
        Assert.Contains("about", observer.Notices[0].Text, StringComparison.Ordinal);
        Assert.Contains(observer.Notices, static notice => notice.Text.Contains("building it again (attempt 2 of 3)", StringComparison.Ordinal) && notice.Item == 2);
        Assert.Equal((2, 2), (observer.Notices[^1].Verified, observer.Notices[^1].Items));
    }

    [Fact]
    public async Task While_scouting_only_explore_subagents_run_and_while_building_the_parent_changes_nothing_itself()
    {
        RoutedModel model = new RoutedModel()
            .Route(
                "Fix the bug.",
                _ => ModelScript.Call(("w1", "write", Write("fix.txt")), ("t1", "task", Implement("build early", "fix.txt"))),
                _ => Tasks(Explore("scout bug")),
                _ => ModelScript.Call(("w2", "write", Write("fix.txt")), ("t2", "task", "{\"profile\":\"implement\",\"prompt\":\"build with no claims\"}")),
                _ => ModelScript.Say("Stopped here."))
            .Route("scout bug", _ => ModelScript.Say("The bug is in fix.txt."));
        var observer = new UltraObserver();
        await using KernelBench bench = await UltraBenchAsync(model, observer);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Fix the bug.", Ct);

        IReadOnlyList<ModelRequest> parent = model.Of("Fix the bug.");
        IReadOnlyList<string> scouting = Results(parent[1]);
        Assert.All(scouting, static result => Assert.Contains("only explore subagents run now", result, StringComparison.Ordinal));
        string[] building = [.. Results(parent[3]).Skip(scouting.Count + 1)];
        Assert.Contains("the builders make the changes", building[0], StringComparison.Ordinal);
        Assert.Contains("each work item names the files it will change", building[1], StringComparison.Ordinal);
        Assert.DoesNotContain(bench.Tools.ToolCalls, static call => call.Tool is "write");
        Assert.Equal("scout", Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<SubagentSpawned>()).Role);
    }

    [Fact]
    public async Task A_checker_that_passes_an_item_without_a_passing_check_of_its_own_leaves_it_not_verified()
    {
        RoutedModel model = new RoutedModel()
            .Route(
                "Tidy the readme.",
                _ => Tasks(Explore("scout readme")),
                _ => Tasks(Implement("build the readme", "README.md")),
                _ => ModelScript.Say("Done; the readme is not verified."))
            .Route("scout readme", _ => ModelScript.Say("The readme is short."))
            .Route("build the readme", _ => CheckBench.Call("write", Write("README.md")), _ => ModelScript.Say("readme built"))
            .Route("Check one finished work item of a plan.", _ => ModelScript.Say("VERDICT: pass\nLooks right to me."));
        var observer = new UltraObserver();
        await using KernelBench bench = await UltraBenchAsync(model, observer);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Tidy the readme.", Ct);

        // Its word is not evidence: without a passing run of the verifiers the item stands as not verified, and is not built again.
        string tail = model.Of("Tidy the readme.")[2].Tail();
        Assert.Contains("item 1 (README.md): not verified: the checker found nothing wrong, but no check of the tests passed", tail, StringComparison.Ordinal);
        Assert.Equal(["scout", "build", "verify"], (await bench.EventsAsync(session.SessionId)).OfType<SubagentSpawned>().Select(static child => child.Role!), StringComparer.Ordinal);
        Assert.Equal(0, observer.Notices[^1].Verified);
    }

    [Fact]
    public async Task A_self_hosted_model_never_runs_an_Ultra_turn()
    {
        RoutedModel model = new RoutedModel()
            .Route("Do it directly.", _ => ModelScript.Call(("w1", "write", Write("direct.txt"))), _ => ModelScript.Say("Done directly."));
        var observer = new UltraObserver();
        await using KernelBench bench = await UltraBenchAsync(model, observer, selfHosted: true);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult turn = await session.PromptAsync("Do it directly.", Ct);

        Assert.Equal("Done directly.", turn.FinalText);
        Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "write" && !KernelBench.IsPreview(call));
        Assert.DoesNotContain("ultra", model.Requests[0].Tail(), StringComparison.Ordinal);
        Assert.Empty(observer.Notices);
    }

    /// <summary>Remembers the Ultra notices, in order.</summary>
    private sealed class UltraObserver : ISessionObserver
    {
        private readonly Lock _gate = new();
        private readonly List<UltraNotice> _notices = [];

        public IReadOnlyList<UltraNotice> Notices
        {
            get
            {
                lock (_gate)
                {
                    return [.. _notices];
                }
            }
        }

        public void OnAssistantText(SessionId sessionId, TurnId turnId, string text)
        {
        }

        public void OnToolCall(SessionId sessionId, TurnId turnId, string tool, string summary)
        {
        }

        public void OnToolResult(SessionId sessionId, TurnId turnId, string tool, bool failed)
        {
        }

        public void OnUltra(SessionId sessionId, TurnId turnId, UltraNotice notice)
        {
            lock (_gate)
            {
                _notices.Add(notice);
            }
        }
    }
}
