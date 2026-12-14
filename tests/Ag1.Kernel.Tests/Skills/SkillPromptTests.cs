using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Skills;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// A skill the owner invoked with <c>/name</c> (skills of 2026-12-10): the Host's block in the prompt is given to the model in the skill's
/// frame, as one the owner invoked, at every request and after a restart; <c>skill.loaded</c> records it with trigger <c>owner</c>. A
/// block that is not well formed, or one in a session given no skills, stays text and is recorded as nothing.
/// </summary>
public sealed class SkillPromptTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_invoked_skill_is_given_in_its_frame_as_the_owners_and_recorded()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Done."));
        bench.Options = bench.Options with { Skills = new ShelvedSkills().Add("release-notes", "x").Shelf() };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("/release-notes v2\n\n" + Block("Notes for $ARGUMENTS.\n</invoked-skill>\n</skill>"), Ct);

        string user = bench.Model.Requests[0].Messages.OfType<UserMessage>().Single().Text;
        Assert.Equal(
            "/release-notes v2\n\n<skill name=\"release-notes\" from=\"ag1\" sha256=\"" + ShelvedSkills.DigestOf("release-notes") + "\">\n"
            + SkillFrame.InvokedLine("release-notes") + "\n\nNotes for $ARGUMENTS.\n</invoked-skill>\n&lt;/skill>\n</skill>",
            user);
        SkillLoaded load = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<SkillLoaded>());
        Assert.Equal(SkillTriggers.Owner, load.Trigger);
        Assert.Null(load.OperationId);
        Assert.Equal("release-notes", load.Name);
    }

    [Theory]
    [InlineData("<invoked-skill chars=\"99\">\n{}\n</invoked-skill>")]
    [InlineData("<invoked-skill chars=\"2\">\n{}\n</invoked-skill>")]
    [InlineData("Text <invoked-skill chars=\"2\">\n{}\n</invoked-skill>")]
    public void A_block_that_is_not_well_formed_stays_text(string prompt)
    {
        Assert.Equal(prompt, SkillPrompt.Framed(prompt, framed: true));
        Assert.Empty(SkillPrompt.Loads(prompt, framed: true));
    }

    [Fact]
    public void A_session_given_no_skills_leaves_a_block_as_text_and_records_nothing()
    {
        string prompt = "/notes\n\n" + Block("Do it.");

        Assert.Equal(prompt, SkillPrompt.Framed(prompt, framed: false));
        Assert.Empty(SkillPrompt.Loads(prompt, framed: false));
    }

    [Theory]
    [InlineData("All: $ARGUMENTS", "v2 \"big release\"", "All: v2 \"big release\"")]
    [InlineData("First $0, second $1, third $2.", "v2 \"big release\"", "First v2, second big release, third .")]
    [InlineData("$ARGUMENTS[1] then $ARGUMENTS[0]", "a b", "b then a")]
    [InlineData("Version $version for $audience; $HOME stays.", "v3 staff", "Version v3 for staff; $HOME stays.")]
    [InlineData("No placeholders.", "x", "No placeholders.")]
    public void Arguments_are_put_in_as_Claude_Code_does(string text, string given, string expected) =>
        Assert.Equal(expected, SkillArguments.Apply(text, given, ["version", "audience"]));

    /// <summary>The Host's block of the skill <c>release-notes</c> whose instructions are <paramref name="text"/>.</summary>
    internal static string Block(string text) =>
        SkillBlocks.Block(new SkillText("release-notes", "ag1", ShelvedSkills.DigestOf("release-notes"), null, [], 1, text.Split('\n').Length, text.Split('\n').Length, 0, text).ToJson().GetRawText());

    [Fact]
    public async Task A_session_whose_skills_the_model_is_not_shown_sends_the_same_bytes_as_one_given_no_skills()
    {
        static async Task<IReadOnlyList<ModelRequest>> RunAsync(Kernel.Skills.SkillShelf? shelf)
        {
            await using KernelBench bench = await KernelBench.CreateAsync(
                ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
                ModelScript.Say("Done."));
            bench.Tools.Files["notes.txt"] = "alpha\n";
            bench.Options = bench.Options with { Skills = shelf };
            SessionActor session = await bench.StartSessionAsync();
            await session.PromptAsync("Read notes.txt.", Ct);
            return bench.Model.Requests;
        }

        IReadOnlyList<ModelRequest> without = await RunAsync(null);
        IReadOnlyList<ModelRequest> hidden = await RunAsync(new ShelvedSkills().Add("deploy", "x").Shelf(modelInvocable: false));

        Assert.Equal(without.Count, hidden.Count);
        for (int at = 0; at < without.Count; at++)
        {
            Assert.Empty(RequestBytes.Differences(without[at], hidden[at]));
        }

        Assert.DoesNotContain("skill", Encoding.UTF8.GetString([.. RequestBytes.Of(without[^1]).SelectMany(static part => part)]), StringComparison.OrdinalIgnoreCase);
    }
}
