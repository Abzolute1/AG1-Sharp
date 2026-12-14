using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Skills;
using Ag1.Kernel.Tests.Subagents;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// The line "applies to this request: NAME. Read it before you start: read {"path":"skill:NAME"}" is an instruction of the harness
/// (trial of candidate 5bb57a4, 2026-12-11): wherever it is shown, the read it names gives the skill. In a goal being planned that read was
/// taken by the repetition guard for a file's path, its identity could not be read, and the model was refused three times with
/// AG1-PTH-011. One test per mode in which the line is shown: plain chat, a goal at work, a rigorous goal, a goal being planned, a goal
/// working its accepted plan, a step of an Ultra turn; and a child agent, which is shown no line.
/// </summary>
public sealed class SkillReadModeTests
{
    private const string Notes = "---\nname: release-notes\ndescription: Writes release notes.\n---\nGroup the commits by kind.\n";

    private const string Request = "Write the release notes for 2.4 from the commits since the last tag";

    private const string Read = """{"path":"skill:release-notes"}""";

    private const string Steps = """{"op":"add","items":[{"text":"Write the notes","produces":["NOTES.md"],"check":"node --test test/notes.test.js","expect":"pass 3"}]}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SkillShelf Shelf() => new(SkillCorpus.Skills, new ShelvedSkills().Add("release-notes", Notes));

    /// <summary>The read named by the line in request <paramref name="shown"/> gave the skill in its frame, as the harness's trigger.</summary>
    private static async Task AssertReadGivenAsync(KernelBench bench, ReactiveModel model, SessionActor session, int shown)
    {
        Assert.Contains(SkillSection.AppliesOne("release-notes"), model.Requests[shown].Tail(), StringComparison.Ordinal);
        ToolResultMessage result = model.Requests[shown + 1].ToolResults()[^1];
        Assert.False(result.IsError, result.Content);
        Assert.StartsWith("<skill name=\"release-notes\"", result.Content, StringComparison.Ordinal);
        Assert.Contains("Group the commits by kind.", result.Content, StringComparison.Ordinal);
        Assert.DoesNotContain(bench.Tools.Calls, static call => string.Equals(call.Tool, "identity", StringComparison.Ordinal) && call.ArgsCanonical.Span.IndexOf("skill:"u8) >= 0);
        SkillLoaded load = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<SkillLoaded>());
        Assert.Equal(("release-notes", SkillTriggers.Harness), (load.Name, load.Trigger));
    }

    private static async Task<(KernelBench Bench, ReactiveModel Model, SessionActor Session)> StartAsync(params Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>[] steps)
    {
        var model = new ReactiveModel(steps);
        KernelBench bench = await KernelBench.CreateAsync();
        await CheckBench.AutonomousAsync(bench, model, "npm.cmd");
        bench.Options = bench.Options with { Skills = Shelf() };
        return (bench, model, await bench.StartSessionAsync());
    }

    [Fact]
    public async Task In_plain_chat_the_read_the_line_names_gives_the_skill()
    {
        (KernelBench bench, ReactiveModel model, SessionActor session) = await StartAsync(_ => CheckBench.Call("read", Read), _ => ModelScript.Say("Done."));
        await using KernelBench _ = bench;

        await session.PromptAsync(Request + ".", Ct);

        await AssertReadGivenAsync(bench, model, session, 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task In_a_goal_at_work_plain_or_rigorous_the_read_the_line_names_gives_the_skill(bool rigorous)
    {
        (KernelBench bench, ReactiveModel model, SessionActor session) = await StartAsync(_ => CheckBench.Call("read", Read), _ => ModelScript.Say("Working on it."));
        await using KernelBench _ = bench;

        await session.StartGoalAsync(new GoalSpec(Request, ["every commit is in one group"], GoalMode.Direct, Rigorous: rigorous), Ct);

        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GoalStarted>());
        await AssertReadGivenAsync(bench, model, session, 0);
    }

    [Fact]
    public async Task In_a_goal_being_planned_the_read_the_line_names_gives_the_skill()
    {
        (KernelBench bench, ReactiveModel model, SessionActor session) = await StartAsync(_ => CheckBench.Call("read", Read), _ => ModelScript.Say("Planning."));
        await using KernelBench _ = bench;

        await session.StartGoalAsync(new GoalSpec(Request, ["every commit is in one group"], GoalMode.PlanFirst), Ct);

        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<PlanAccepted>());
        await AssertReadGivenAsync(bench, model, session, 0);
    }

    [Fact]
    public async Task In_a_goal_working_its_accepted_plan_a_skill_read_gives_the_skill()
    {
        (KernelBench bench, ReactiveModel model, SessionActor session) = await StartAsync(
            _ => CheckBench.Call("submit_plan", Steps),
            _ => CheckBench.Call("submit_plan", """{"op":"submit","title":"Write the notes"}"""),
            _ => ModelScript.Say("Accepted."),
            _ => CheckBench.Call("read", Read),
            _ => ModelScript.Say("Done."));
        await using KernelBench _ = bench;
        bench.Presenter.Approve();

        await session.StartGoalAsync(new GoalSpec(Request, ["every commit is in one group"], GoalMode.PlanFirst), Ct);
        await session.PromptAsync("Go on with the first step.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.True(CheckBench.Index(events, static e => e is PlanAccepted) < CheckBench.Index(events, static e => e is SkillLoaded));
        int read = model.Requests.Count - 2;
        Assert.Contains("<skills>", model.Requests[read].Tail(), StringComparison.Ordinal);
        ToolResultMessage result = model.Requests[read + 1].ToolResults()[^1];
        Assert.False(result.IsError, result.Content);
        Assert.StartsWith("<skill name=\"release-notes\"", result.Content, StringComparison.Ordinal);
        Assert.DoesNotContain(bench.Tools.Calls, static call => string.Equals(call.Tool, "identity", StringComparison.Ordinal) && call.ArgsCanonical.Span.IndexOf("skill:"u8) >= 0);
    }

    [Fact]
    public async Task In_the_scouting_step_of_an_Ultra_turn_the_read_the_line_names_gives_the_skill()
    {
        RoutedModel model = new RoutedModel()
            .Route(
                Request + ".",
                _ => CheckBench.Call("read", Read),
                _ => ParallelSubagentTests.Tasks(ParallelSubagentTests.Explore("scout commits")),
                _ => ModelScript.Say("Done."))
            .Route("scout commits", _ => ModelScript.Say("Three commits."));
        await using KernelBench bench = await ParallelSubagentTests.BenchAsync(model, agents: 2);
        bench.Options = bench.Options with { Ultra = true, Provider = Domain.Providers.ProviderProfile.AnthropicDefault, Skills = Shelf() };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync(Request + ".", Ct);

        ModelRequest[] parent = [.. model.Requests.Where(static request => request.Messages.OfType<UserMessage>().Any(static message => message.Text.Contains(Request, StringComparison.Ordinal)))];
        Assert.Contains(SkillSection.AppliesOne("release-notes"), parent[0].Tail(), StringComparison.Ordinal);
        ToolResultMessage result = parent[1].ToolResults()[^1];
        Assert.False(result.IsError, result.Content);
        Assert.StartsWith("<skill name=\"release-notes\"", result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_a_goal_at_work_a_read_of_a_file_that_does_not_exist_gets_the_readers_own_answer_not_the_guards()
    {
        (KernelBench bench, ReactiveModel model, SessionActor session) = await StartAsync(_ => CheckBench.Call("read", """{"path":"notes/missing.md"}"""), _ => ModelScript.Say("Working on it."));
        await using KernelBench _ = bench;

        await session.StartGoalAsync(new GoalSpec(Request, ["every commit is in one group"], GoalMode.Direct), Ct);

        ToolResultMessage result = model.Requests[1].ToolResults()[^1];
        Assert.Contains("'notes/missing.md' does not exist.", result.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("could not be read", result.Content, StringComparison.Ordinal);
        Assert.DoesNotContain((await bench.EventsAsync(session.SessionId)).OfType<OpProposed>(), static proposed => proposed.Kind.EndsWith(".refused", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_child_of_a_goal_at_work_is_shown_no_line_and_its_parent_reads_the_skill()
    {
        var model = new ReactiveModel(
            _ => CheckBench.Call("read", Read),
            _ => ModelScript.Call(("t1", "task", """{"profile":"explore","prompt":"Find the commits since the last tag."}""")),
            _ => ModelScript.Say("Three commits."),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await CheckBench.AutonomousAsync(bench, model, "npm.cmd");
        bench.Options = bench.Options with { Skills = Shelf() };
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec(Request, ["every commit is in one group"], GoalMode.Direct), Ct);

        await AssertReadGivenAsync(bench, model, session, 0);
        Assert.DoesNotContain("<skills>", model.Requests[2].Tail(), StringComparison.Ordinal);
        Assert.DoesNotContain("applies to this request", model.Requests[2].Tail(), StringComparison.Ordinal);
    }
}
