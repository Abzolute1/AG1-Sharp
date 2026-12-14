using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// The harness from the model's seat (rows D-P8-102 and D-P8-103, plan revision 180): a plain chat is shown the smallest list that does
/// the work and finishes with no bookkeeping call; the tools of long, checked work come with a goal and stay; a hidden tool the model
/// names is refused in one line that says why and what to use instead.
/// </summary>
public sealed class ModelSeatTests
{
    private static readonly string[] Bookkeeping = ["todo", "task_state", "memory", "episode", "check", "complete"];

    private static readonly string[] GoalOnly = ["task_state", "episode", "source_context", "check", "complete"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string[] Shown(ModelRequest request) => [.. request.Tools.Select(static tool => tool.Name)];

    [Fact]
    public async Task Search_the_web_and_summarise_is_shown_the_small_list_and_finishes_with_no_bookkeeping_call()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "web_search", """{"query":"qwen 4 release"}""")),
            ModelScript.Call(("c2", "web_fetch", """{"url":"https://qwen.example.org/blog/qwen4"}""")),
            ModelScript.Say("Qwen 4 was released on 28 November; the post lists its sizes."));
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [.. bench.Tools.Environment.Tiers.Union([ContainmentTier.WriteNet])] };
        bench.Tools.On("web_search", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, "{}")));
        bench.Tools.On("web_fetch", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, "{}")));
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Search the web for the Qwen 4 release and summarise it.", Ct);

        Assert.Equal(3, bench.Model.Requests.Count);
        foreach (ModelRequest request in bench.Model.Requests)
        {
            string[] shown = Shown(request);
            Assert.Contains("web_search", shown, StringComparer.Ordinal);
            Assert.Contains("todo", shown, StringComparer.Ordinal);
            Assert.Contains("memory", shown, StringComparer.Ordinal);
            Assert.All([.. GoalOnly, "submit_plan", "submit_summary"], hidden => Assert.DoesNotContain(hidden, shown, StringComparer.Ordinal));

            // No nudge towards a list in a turn this short.
            Assert.DoesNotContain("<todo>", ((TailMessage)request.Messages[^1]).Text, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(bench.Model.Requests[^1].Messages.OfType<AssistantMessage>().SelectMany(static answer => answer.Blocks.OfType<ToolCallBlock>()), call => Bookkeeping.Contains(call.Name, StringComparer.Ordinal));
        Assert.Equal(["web_search", "web_fetch"], bench.Tools.ToolCalls.Select(static call => call.Tool), StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_plain_question_is_one_request_with_the_small_list_and_no_call()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("A byte is eight bits."));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("How many bits are in a byte?", Ct);

        ModelRequest asked = Assert.Single(bench.Model.Requests);
        Assert.All([.. GoalOnly, "submit_plan", "submit_summary", "web_download"], hidden => Assert.DoesNotContain(hidden, Shown(asked), StringComparer.Ordinal));
        Assert.Empty(bench.Tools.ToolCalls);
    }

    [Theory]
    [InlineData("complete", """{"evidence":[],"summary":"done"}""", "complete is offered only while a goal runs")]
    [InlineData("check", """{"kind":"test"}""", "To build or test now, run the command with shell.")]
    [InlineData("web_download", """{"url":"https://example.com/a.png","path":"a.png","expectedSha256":"absent"}""", "web_download is offered only while a goal runs, once any plan is accepted. Read a page's text with web_fetch.")]
    [InlineData("task_state", """{"op":"get"}""", "Use todo for a list of steps")]
    [InlineData("submit_summary", """{"objective":"x","currentState":"x","nextSteps":[],"failedApproaches":[],"decisions":[],"openItems":[],"fileRefs":[],"evidenceRefs":[]}""", "it has not. Go on with the work.")]
    public async Task A_hidden_tool_the_model_names_is_refused_in_one_line_with_why_and_runs_nothing(string tool, string arguments, string why)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", tool, arguments)), ModelScript.Say("Done."));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Go on.", Ct);

        string result = bench.Model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content;
        Assert.Contains(why, result, StringComparison.Ordinal);

        // web_download tells its failures in plain words, without the class and code (its PlainFailures).
        Assert.Equal(!string.Equals(tool, "web_download", StringComparison.Ordinal), result.Contains("(AG1-TOL-001)", StringComparison.Ordinal));
        Assert.Empty(bench.Tools.ToolCalls);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Contains(events.OfType<OpProposed>(), proposed => string.Equals(proposed.Kind, tool + ".refused", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_goal_brings_the_tools_of_checked_work_and_they_stay_after_a_restart_and_after_the_goal()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("First."), ModelScript.Say("Goal."), ModelScript.Say("After."));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Hello.", Ct);
        await session.StartGoalAsync(new GoalSpec("Read the files", [], GoalMode.Direct), Ct);

        string[] plain = Shown(bench.Model.Requests[0]);
        string[] goal = Shown(bench.Model.Requests[1]);
        Assert.All(GoalOnly, tool => Assert.DoesNotContain(tool, plain, StringComparer.Ordinal));
        Assert.All(GoalOnly, tool => Assert.Contains(tool, goal, StringComparer.Ordinal));
        Assert.DoesNotContain("submit_plan", goal, StringComparer.Ordinal);
        Assert.DoesNotContain("submit_summary", goal, StringComparer.Ordinal);

        // A direct goal's work has begun: web_download comes with it (2026-12-10).
        Assert.DoesNotContain("web_download", plain, StringComparer.Ordinal);
        Assert.Contains("web_download", goal, StringComparer.Ordinal);

        // The list changed once, between turns, and the history was rebuilt under it as a change of configuration.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Contains(events.OfType<ContextRebased>(), static rebased => rebased.Reason == RebaseReason.ConfigurationChanged);

        await bench.CrashAndRestartAsync();
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("And now?", Ct);
        Assert.Equal(goal, Shown(bench.Model.Requests[^1]));
    }

    [Fact]
    public async Task A_goal_planned_first_is_shown_submit_plan_and_a_direct_one_is_not()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("I will plan."));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Plan the change", [], GoalMode.PlanFirst), Ct);

        string[] shown = Shown(Assert.Single(bench.Model.Requests));
        Assert.Contains("submit_plan", shown, StringComparer.Ordinal);
        Assert.All(GoalOnly.Where(static tool => tool is not "complete"), tool => Assert.Contains(tool, shown, StringComparer.Ordinal));
        Assert.DoesNotContain("submit_summary", shown, StringComparer.Ordinal);

        // Planning changes nothing, so the tools that change the workspace or complete come only once the plan is accepted.
        Assert.DoesNotContain("web_download", shown, StringComparer.Ordinal);
        Assert.All(ShownTools.ChangeTools, tool => Assert.DoesNotContain(tool, shown, StringComparer.Ordinal));
    }
}
