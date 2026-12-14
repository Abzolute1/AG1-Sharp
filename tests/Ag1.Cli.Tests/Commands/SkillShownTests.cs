using Ag1.Cli.Commands;
using Ag1.Contracts.Tools;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s session read</c> of a prompt that invoked a skill (skills of 2026-12-10): the owner's words, and one line per skill in place of
/// its text; a prompt cut inside a block says so; a prompt without one is as it was.
/// </summary>
public sealed class SkillShownTests
{
    private const string Data = """{"skill":"release-notes","from":"ag1","sha256":"sha256:00","files":[],"firstLine":1,"lineCount":2,"totalLines":2,"commands":0,"text":"One.\nTwo."}""";

    [Fact]
    public void An_invoked_skill_is_shown_as_one_line_after_the_owners_words()
    {
        string prompt = "/release-notes v2\n\n" + SkillBlocks.Block(Data);

        Assert.Equal("/release-notes v2\n\n[skill release-notes invoked with /release-notes: 2 of its 2 lines given to the model]", SkillShown.Prompt(prompt));
    }

    [Fact]
    public void A_prompt_cut_inside_a_block_says_so_and_one_without_a_block_is_unchanged()
    {
        string cut = ("/release-notes\n\n" + SkillBlocks.Block(Data))[..60];

        Assert.Equal("/release-notes\n\n[skill invoked; the prompt is cut before its end]", SkillShown.Prompt(cut));
        Assert.Equal("Just words.", SkillShown.Prompt("Just words."));
    }
}
