using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Skills;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// A goal whose objective starts with the owner's <c>/name</c> (2026-12-11): the skill the Host placed reaches the model once, in the
/// skill's frame, in the goal's opening message, and is recorded as the owner's; the objective the goal keeps and shows in the state is the
/// owner's words, so the state sent with every request is the one a goal without the skill is sent; the offer to plan a large goal first is
/// made by its terms alone, and the goal its answer starts carries the skill.
/// </summary>
public sealed class SkillGoalInvokedTests
{
    private const string Body = "Group the commits by kind; write one line per change.";

    private const string Objective = "/release-notes v2.4";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SkillShelf Shelf() => new ShelvedSkills().Add("release-notes", "---\nname: release-notes\ndescription: Writes release notes.\n---\n" + Body + "\n").Shelf();

    private static async Task<(KernelBench Bench, SessionActor Session)> GoalAsync(string? invoked, bool offers = false, params string[] criteria)
    {
        KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Working on it."), ModelScript.Say("Still working."), ModelScript.Say("Done."));
        bench.Options = bench.Options with { Skills = Shelf(), OffersPlanFirst = offers ? static () => true : null };
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(new GoalSpec(Objective, criteria.Length == 0 ? ["every commit is in one group"] : criteria, GoalMode.Direct) { Invoked = invoked }, Ct);
        await session.PromptAsync("Go on.", Ct);
        return (bench, session);
    }

    /// <summary>A tail without its skills section, which names the skills in use and is the same size whatever they hold.</summary>
    private static string WithoutSkills(string tail)
    {
        int at = tail.IndexOf("<skills>", StringComparison.Ordinal);
        return at < 0 ? tail : tail[..at];
    }

    [Fact]
    public async Task The_skill_reaches_the_model_once_in_the_opening_message_and_the_kept_objective_is_the_owners_words()
    {
        (KernelBench bench, SessionActor session) = await GoalAsync(SkillPromptTests.Block(Body));
        await using KernelBench _ = bench;

        string opening = bench.Model.Requests[0].Messages.OfType<UserMessage>().First().Text;
        Assert.StartsWith("Goal: " + Objective + "\n", opening, StringComparison.Ordinal);
        Assert.Contains(SkillFrame.InvokedLine("release-notes"), opening, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(opening, System.Text.RegularExpressions.Regex.Escape(Body), System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
        Assert.All(bench.Model.Requests, static request => Assert.DoesNotContain(Body, request.Tail(), StringComparison.Ordinal));
        Assert.All(bench.Model.Requests, static request => Assert.Single(request.Messages.OfType<UserMessage>(), static message => message.Text.Contains(Body, StringComparison.Ordinal)));

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(Objective, Assert.Single(events.OfType<GoalStarted>()).Objective);
        SkillLoaded load = Assert.Single(events.OfType<SkillLoaded>());
        Assert.Equal(("release-notes", SkillTriggers.Owner), (load.Name, load.Trigger));
        Assert.Empty(events.OfType<SkillSuggested>());
    }

    [Fact]
    public async Task The_state_sent_with_each_request_does_not_grow_by_the_skill()
    {
        (KernelBench withSkill, _) = await GoalAsync(SkillPromptTests.Block(Body));
        await using KernelBench one = withSkill;
        (KernelBench without, _) = await GoalAsync(invoked: null);
        await using KernelBench other = without;

        Assert.Equal(without.Model.Requests.Count, withSkill.Model.Requests.Count);
        for (int at = 0; at < withSkill.Model.Requests.Count; at++)
        {
            string tail = WithoutSkills(withSkill.Model.Requests[at].Tail());
            Assert.Equal(WithoutSkills(without.Model.Requests[at].Tail()), tail);
            Assert.Contains("objective: " + Objective, tail, StringComparison.Ordinal);
        }

    }

    /// <summary>
    /// The offer to plan first is made by the same rule with a skill as without (corrected 2026-12-11: a goal that started a skill was never
    /// offered, on the wrong belief that the goal the answer starts would go without the skill). A skill is a way of working, not terms: its
    /// size counts for nothing, so a small goal with a large skill is not offered and a large one is; the offer's turn, which holds the skill,
    /// is given to the model with the goal the answer starts, so the model has the skill once, and it is recorded once.
    /// </summary>
    [Theory]
    [InlineData(PlanOffer.PlanFirst, GoalMode.PlanFirst)]
    [InlineData(PlanOffer.StartNow, GoalMode.Direct)]
    public async Task A_goal_that_starts_a_skill_is_offered_plan_first_by_its_terms_alone_and_the_model_has_the_skill_once(string reply, GoalMode started)
    {
        string large = string.Concat(Enumerable.Repeat(Body + "\n", 400));
        string[] criteria = [.. Enumerable.Range(1, 8).Select(static i => "Rule " + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + " holds")];
        (KernelBench small, SessionActor few) = await GoalAsync(SkillPromptTests.Block(large), offers: true);
        await using KernelBench one = small;
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Working on it."), ModelScript.Say("Still working."), ModelScript.Say("Done."));
        bench.Options = bench.Options with { Skills = Shelf(), OffersPlanFirst = static () => true };
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec(Objective, criteria, GoalMode.Direct) { Invoked = SkillPromptTests.Block(Body) }, Ct);
        int offered = bench.Model.Requests.Count;
        await session.PromptAsync(reply, Ct);

        Assert.Empty((await small.EventsAsync(few.SessionId)).OfType<OfferMade>());
        Assert.Equal(GoalMode.Direct, Assert.Single((await small.EventsAsync(few.SessionId)).OfType<GoalStarted>()).Mode);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(0, offered);
        Assert.Single(events.OfType<OfferMade>());
        GoalStarted goal = Assert.Single(events.OfType<GoalStarted>());
        Assert.Equal((Objective, started), (goal.Objective, goal.Mode));
        SkillLoaded load = Assert.Single(events.OfType<SkillLoaded>());
        Assert.Equal(("release-notes", SkillTriggers.Owner), (load.Name, load.Trigger));
        Assert.All(bench.Model.Requests, request =>
        {
            string given = string.Join("\n", request.Messages.OfType<UserMessage>().Select(static message => message.Text));
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(given, System.Text.RegularExpressions.Regex.Escape(Body), System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(given, System.Text.RegularExpressions.Regex.Escape(SkillFrame.InvokedLine("release-notes")), System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
        });
    }
}
