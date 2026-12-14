using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Skills;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// The match in a session (skills of 2026-12-10): an owner's request for a skill is recorded with <c>skill.suggested</c> at the turn's
/// start, and the tail says it applies until the turn ends or the model reads it, which is then the harness's trigger; it is not said again
/// at the next turn; a skill the owner invoked or one already in use is not suggested; a turn the harness starts is never matched; a goal
/// is matched on its statement at its start.
/// </summary>
public sealed class SkillSuggestionTests
{
    private const string Notes = "---\nname: release-notes\ndescription: Writes release notes.\n---\nGroup the commits by kind.\n";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SkillShelf Shelf() => new(SkillCorpus.Skills, new ShelvedSkills().Add("release-notes", Notes));

    [Fact]
    public async Task A_matched_request_says_the_skill_applies_until_it_is_read_which_is_the_harness_trigger()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "ls", """{"path":"."}""")),
            ModelScript.Call(("c2", "read", """{"path":"skill:release-notes"}""")),
            ModelScript.Say("Done."),
            ModelScript.Say("Again."));
        bench.Options = bench.Options with { Skills = Shelf() };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Draft the release notes for version 2.4 from the commits since the last tag.", Ct);
        await session.PromptAsync("Thanks, now tidy the README.", Ct);

        string applies = SkillSection.AppliesOne("release-notes");
        Assert.EndsWith(applies + "\n</skills>", bench.Model.Requests[0].Tail(), StringComparison.Ordinal);
        Assert.EndsWith(applies + "\n</skills>", bench.Model.Requests[1].Tail(), StringComparison.Ordinal);
        Assert.DoesNotContain("applies to this request", bench.Model.Requests[2].Tail(), StringComparison.Ordinal);
        Assert.DoesNotContain("applies to this request", bench.Model.Requests[3].Tail(), StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(["release-notes"], Assert.Single(events.OfType<SkillSuggested>()).Names, StringComparer.Ordinal);
        Assert.Equal(SkillTriggers.Harness, Assert.Single(events.OfType<SkillLoaded>()).Trigger);
    }

    [Fact]
    public void An_invoked_skill_one_in_use_and_a_harness_turn_are_not_matched()
    {
        string request = "Draft the release notes for version 2.4 from the commits since the last tag.";
        string invoked = "/release-notes 2.4\n\n" + SkillPromptTests.Block("Notes.");

        Assert.Single(SkillTurn.Events(request, Shelf(), harnessTurn: false, []).OfType<SkillSuggested>());
        Assert.Empty(SkillTurn.Events(request, Shelf(), harnessTurn: true, []).OfType<SkillSuggested>());
        Assert.Empty(SkillTurn.Events(request, Shelf(), harnessTurn: false, ["release-notes"]).OfType<SkillSuggested>());
        Assert.Empty(SkillTurn.Events(invoked, Shelf(), harnessTurn: false, []).OfType<SkillSuggested>());
        Assert.Single(SkillTurn.Events(invoked, Shelf(), harnessTurn: false, []).OfType<SkillLoaded>());
        Assert.Empty(SkillTurn.Events(request, null, harnessTurn: false, []));
    }

    /// <summary>The skills this repository ships, listed as the Host lists them.</summary>
    private static SkillShelf Shipped() => new(
        [.. Directory.GetDirectories(Path.Combine(Ag1.Testing.RepositoryPaths.Root, "skills")).Select(static folder =>
        {
            string name = Path.GetFileName(folder);
            SkillDocument skill = SkillDocument.Parse(name, File.ReadAllBytes(Path.Combine(folder, "SKILL.md")), out _)!;
            return new SkillListing(name, skill.Listing, "sha256:00", skill.ModelInvocable, skill.UserInvocable);
        })],
        new ShelvedSkills());

    [Fact]
    public void A_turn_in_which_the_owner_started_a_skill_is_told_to_read_no_other_and_the_same_words_without_it_are_matched()
    {
        // Trial of candidate 5bb57a4, session ses_01a263fc9bf57541b4c8722974ca7196: the owner's /debugging was told
        // "applies to this request: strengthen-tests", the matcher's next best once debugging was left out.
        const string Words = "The tests of this project fail when npm test runs. Find the cause and fix it. SPEC.md describes how the code must behave.";
        string invoked = "/debugging " + Words + "\n\n" + SkillBlocks.Block(new SkillText("debugging", "ag1", ShelvedSkills.DigestOf("debugging"), null, [], 1, 1, 1, 0, "Find the cause.").ToJson().GetRawText());

        Assert.Equal(["debugging"], Assert.Single(SkillTurn.Events(Words, Shipped(), harnessTurn: false, []).OfType<SkillSuggested>()).Names, StringComparer.Ordinal);
        Assert.Equal(["strengthen-tests"], SkillMatcher.Suggest(Shipped(), "/debugging " + Words, ["debugging"]), StringComparer.Ordinal);
        EventPayload started = Assert.Single(SkillTurn.Events(invoked, Shipped(), harnessTurn: false, []));
        Assert.Equal(("debugging", SkillTriggers.Owner), (((SkillLoaded)started).Name, ((SkillLoaded)started).Trigger));
    }

    [Fact]
    public async Task A_goal_is_matched_on_its_statement_at_its_start()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Working on it."));
        bench.Options = bench.Options with { Skills = Shelf() };
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Write the release notes for 2.4 from the commits since the last tag", ["every commit is in one group"], GoalMode.Direct), Ct);

        Assert.Equal(["release-notes"], Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<SkillSuggested>()).Names, StringComparer.Ordinal);
    }
}
