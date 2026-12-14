using System.Globalization;
using Ag1.Domain.Policy;
using Ag1.Kernel.Context;
using Ag1.Kernel.Skills;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// The tail's list of skills (skills of 2026-12-10): one header line and one line per skill the model is shown, in name order, within
/// about 800 tokens however many skills are installed; those that do not fit are named. A session given no skill the model is shown has
/// no section, so its tail is what it was before skills.
/// </summary>
public sealed class SkillSectionTests
{
    private static readonly ShelvedSkills Source = new();

    [Fact]
    public void No_shelf_and_a_shelf_of_owner_only_skills_give_no_section_and_the_tail_is_unchanged()
    {
        var bare = new ContextTail(SessionMode.Interactive, false, []);
        SkillShelf ownerOnly = new([new SkillListing("deploy", "Deploys.", "sha256:00", ModelInvocable: false)], Source);

        Assert.Empty(SkillSection.Lines(null));
        Assert.Empty(SkillSection.Lines(new SkillShelf([], Source)));
        Assert.Empty(SkillSection.Lines(ownerOnly));
        Assert.Equal(bare.Render(), (bare with { Skills = SkillSection.Lines(ownerOnly) }).Render());
        Assert.DoesNotContain("<skills>", bare.Render(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_section_is_last_with_the_header_and_a_line_per_skill_in_name_order()
    {
        SkillShelf shelf = new([new SkillListing("zeta", "Last one.", "sha256:01"), new SkillListing("alpha", "First one.", "sha256:02")], Source);

        string tail = new ContextTail(SessionMode.Interactive, false, [], Memory: ["m"]) { Skills = SkillSection.Lines(shelf) }.Render();

        Assert.EndsWith("\n<skills>\n" + SkillSection.Header + "\nalpha: First one.\nzeta: Last one.\n</skills>", tail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(10)]
    [InlineData(50)]
    public void The_section_stays_within_its_budget_and_names_the_skills_that_do_not_fit(int count)
    {
        SkillShelf shelf = Shelf(count);

        IReadOnlyList<string> lines = SkillSection.Lines(shelf);
        int units = Units(lines);
        int tokens = (units + 2) / 3;

        Assert.True(tokens <= SkillBudgets.ListTokens, string.Create(CultureInfo.InvariantCulture, $"{count} skills take {tokens} tokens"));
        Assert.All(lines.Skip(1), static line => Assert.True(line.Length <= SkillBudgets.LineChars + 400, line));
        int listed = lines.Count(static line => !line.StartsWith(SkillSection.MoreLead, StringComparison.Ordinal)) - 1;
        if (listed < count)
        {
            Assert.StartsWith(SkillSection.MoreLead, lines[^1], StringComparison.Ordinal);
            int named = lines[^1][SkillSection.MoreLead.Length..].Split(", ").Length;
            Assert.True(listed + named >= Math.Min(count, listed + 8) || lines[^1].Contains(" more", StringComparison.Ordinal));
        }

        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{count} skills: {units} units, about {tokens} tokens, {listed} listed"));
    }

    [Fact]
    public void A_long_description_is_cut_at_a_word()
    {
        SkillShelf shelf = new([new SkillListing("wordy", string.Join(' ', Enumerable.Repeat("word", 200)), "sha256:03")], Source);

        string line = SkillSection.Lines(shelf)[1];

        Assert.True(line.Length <= SkillBudgets.LineChars, line);
        Assert.EndsWith("word…", line, StringComparison.Ordinal);
    }

    /// <summary>The units the section takes in the tail, its tags and line ends included.</summary>
    internal static int Units(IReadOnlyList<string> lines) =>
        lines.Count == 0 ? 0 : "\n<skills>\n</skills>".Length + lines.Sum(static line => line.Length + 1);

    /// <summary>A shelf of <paramref name="count"/> skills with descriptions as long as published skills' usually are.</summary>
    internal static SkillShelf Shelf(int count) =>
        new([.. Enumerable.Range(1, count).Select(static at => new SkillListing(
            string.Create(CultureInfo.InvariantCulture, $"skill-number-{at:00}"),
            "Writes and checks release notes from the commits since the last tag. Use when the user asks for release notes, a changelog or what changed.",
            "sha256:04"))], Source);
}
