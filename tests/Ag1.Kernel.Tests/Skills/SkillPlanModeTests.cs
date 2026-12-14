using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Skills;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// Skills in plan mode (2026-12-11): a goal that works an accepted plan is not shown <c>task_state</c>, and the harness's offer of plan
/// first ends a turn with no model request. Neither changes what skills do: a failed strength check in a plan's work names
/// <c>strengthen-tests</c>, a skill the owner invokes with <c>/name</c> while the plan is worked is given and recorded as the owner's, and
/// an offer's turn, which asks no model, loads no skill; the owner's own words after it, a <c>/name</c> among them, go to the model with
/// the skill and start no goal.
/// </summary>
public sealed class SkillPlanModeTests
{
    private const string Steps =
        """{"op":"add","items":[{"text":"Write the store","produces":["src/store.js"],"check":"node --test test/store.test.js","expect":"pass 3"}]}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_plan_worked_without_task_state_still_names_the_skill_in_a_failed_strength_check_and_takes_an_owners_skill()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", """{"op":"submit","title":"Build the store"}"""),
            _ => ModelScript.Say("Accepted."),
            _ => Call("check", """{"kind":"strength","verifier":"node"}"""),
            _ => ModelScript.Say("Seen."),
            _ => ModelScript.Say("Seen."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "npm.cmd");
        bench.Tools.Environment = bench.Tools.Environment with { Interpreters = [.. bench.Tools.Environment.Interpreters, ScriptedToolHost.Pinned("cmd", "C:/Windows/System32/cmd.exe")] };
        bench.Tools.Files["package.json"] = """{"name":"store","scripts":{"test":"node --test"}}""";
        bench.Tools.Files["src/store.js"] = "export function createStore(path) { return { path }; }\n";
        bench.Tools.On("check", StrengthSkillTests.StrengthAsync);
        bench.Presenter.Approve();
        bench.Options = bench.Options with { Skills = StrengthSkillTests.Shelf("installed") };
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(new GoalSpec("Build the store", [], GoalMode.PlanFirst, Rigorous: true), Ct);

        await session.PromptAsync("/release-notes v2\n\n" + SkillPromptTests.Block("Notes for v2."), Ct);

        // The plan is worked: task_state is not shown in the turn that checks.
        Assert.DoesNotContain("task_state", model.Requests[3].Tools.Select(static tool => tool.Name), StringComparer.Ordinal);
        Assert.Contains(" The skill strengthen-tests shows how to write a test for each kind of change, with a worked example: read skill:strengthen-tests before you change the tests.", Result(model, 4), StringComparison.Ordinal);
        Assert.Contains(SkillFrame.InvokedLine("release-notes"), model.Requests[3].Messages.OfType<UserMessage>().Last().Text, StringComparison.Ordinal);
        SkillLoaded load = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<SkillLoaded>());
        Assert.Equal(("release-notes", SkillTriggers.Owner), (load.Name, load.Trigger));
    }

    [Fact]
    public async Task The_harness_offers_turn_loads_no_skill_and_an_owners_skill_after_it_goes_to_the_model_and_starts_no_goal()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Notes."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Options = bench.Options with { OffersPlanFirst = static () => true, Skills = new ShelvedSkills().Add("release-notes", "x").Shelf() };
        SessionActor session = await bench.StartSessionAsync();
        string[] criteria = [.. Enumerable.Range(1, 8).Select(static i => "Rule " + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + " holds")];

        await session.StartGoalAsync(new GoalSpec("Build the store", criteria, GoalMode.Direct), Ct);
        IReadOnlyList<EventPayload> offered = await bench.EventsAsync(session.SessionId);
        await session.PromptAsync("/release-notes v2\n\n" + SkillPromptTests.Block("Notes for v2."), Ct);

        Assert.Equal(OfferOrigins.Harness, Assert.Single(offered.OfType<OfferMade>()).Origin);
        Assert.Empty(offered.OfType<SkillLoaded>());
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(("release-notes", SkillTriggers.Owner), (Assert.Single(events.OfType<SkillLoaded>()).Name, Assert.Single(events.OfType<SkillLoaded>()).Trigger));
        Assert.Empty(events.OfType<GoalStarted>());
        Assert.Contains(SkillFrame.InvokedLine("release-notes"), Assert.Single(model.Requests).Messages.OfType<UserMessage>().Last().Text, StringComparison.Ordinal);
    }
}
