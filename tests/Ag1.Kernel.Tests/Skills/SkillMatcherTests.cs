using System.Globalization;
using Ag1.Kernel.Skills;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// The matcher (skills of 2026-12-10) on its corpus: its precision, the share of its suggestions that were right, and its recall, the share
/// of the requests that are for a skill whose skill it suggested, at the thresholds of <see cref="SkillMatchThresholds"/>; and the rules
/// that do not depend on them: at most one suggestion, two only on a near tie; never a skill the model is not shown or one left out.
/// </summary>
public sealed class SkillMatcherTests
{
    private static readonly SkillShelf Shelf = new(SkillCorpus.Skills, new ShelvedSkills());

    /// <summary>The least precision the corpus must show.</summary>
    private const double PrecisionFloor = 0.9;

    /// <summary>The least recall the corpus must show.</summary>
    private const double RecallFloor = 0.75;

    [Fact]
    public void On_its_corpus_the_matcher_is_precise_and_finds_most_skills()
    {
        (double precision, double recall, IReadOnlyList<string> misses) = Score();

        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(CultureInfo.InvariantCulture, $"precision {precision:F3}, recall {recall:F3}"));
        Assert.True(precision >= PrecisionFloor && recall >= RecallFloor, string.Create(CultureInfo.InvariantCulture, $"precision {precision:F3}, recall {recall:F3}; wrong or missed: {string.Join(" | ", misses)}"));
    }

    [Fact]
    public void It_suggests_at_most_two_and_never_a_skill_left_out_or_hidden()
    {
        SkillShelf hidden = new([.. SkillCorpus.Skills.Select(static skill => skill with { ModelInvocable = !string.Equals(skill.Name, "release-notes", StringComparison.Ordinal) })], new ShelvedSkills());

        Assert.All(SkillCorpus.Requests, static one => Assert.True(SkillMatcher.Suggest(Shelf, one.Request).Count <= 2));
        Assert.Empty(SkillMatcher.Suggest(hidden, "Draft the release notes for version 2.4 from the commits since the last tag."));
        Assert.Empty(SkillMatcher.Suggest(Shelf, "Draft the release notes for version 2.4 from the commits since the last tag.", ["release-notes"]));
        Assert.Empty(SkillMatcher.Suggest(null, "Draft the release notes."));
        Assert.Equal(SkillMatcher.Suggest(Shelf, "Upgrade the outdated npm packages."), SkillMatcher.Suggest(Shelf, "Upgrade the outdated npm packages."));
    }

    [Fact]
    public void On_a_shelf_of_one_skill_alone_the_matcher_still_finds_it_and_stays_precise()
    {
        // A fresh installation has only its bundled skills: each corpus skill alone on a shelf, asked every request of the corpus.
        int suggested = 0;
        int right = 0;
        int expected = 0;
        var wrong = new List<string>();
        foreach (SkillListing skill in SkillCorpus.Skills)
        {
            SkillShelf alone = new([skill], new ShelvedSkills());
            foreach ((string request, string? wanted) in SkillCorpus.Requests)
            {
                bool forIt = string.Equals(wanted, skill.Name, StringComparison.Ordinal);
                bool got = SkillMatcher.Suggest(alone, request).Count == 1;
                suggested += got ? 1 : 0;
                right += got && forIt ? 1 : 0;
                expected += forIt ? 1 : 0;
                if (got != forIt)
                {
                    wrong.Add($"{skill.Name} alone: {request} -> {(got ? "suggested" : "not suggested")}");
                }
            }
        }

        double precision = suggested == 0 ? 1 : (double)right / suggested;
        double recall = (double)right / expected;
        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(CultureInfo.InvariantCulture, $"one skill alone: precision {precision:F3}, recall {recall:F3}\n{string.Join("\n", wrong)}"));
        Assert.True(precision >= PrecisionFloor && recall >= RecallFloor, string.Create(CultureInfo.InvariantCulture, $"precision {precision:F3}, recall {recall:F3}; {string.Join(" | ", wrong)}"));
    }

    /// <summary>The corpus's precision and recall, and each request the matcher got wrong.</summary>
    internal static (double Precision, double Recall, IReadOnlyList<string> Misses) Score()
    {
        int suggested = 0;
        int right = 0;
        int expected = 0;
        int found = 0;
        var misses = new List<string>();
        foreach ((string request, string? skill) in SkillCorpus.Requests)
        {
            IReadOnlyList<string> got = SkillMatcher.Suggest(Shelf, request);
            suggested += got.Count;
            right += got.Count(name => string.Equals(name, skill, StringComparison.Ordinal));
            expected += skill is null ? 0 : 1;
            found += skill is not null && got.Contains(skill, StringComparer.Ordinal) ? 1 : 0;
            if (!(skill is null ? got.Count == 0 : got.Contains(skill, StringComparer.Ordinal) && got.Count == 1))
            {
                misses.Add($"{request} -> [{string.Join(", ", got)}] expected {skill ?? "none"}");
            }
        }

        return (suggested == 0 ? 1 : (double)right / suggested, (double)found / expected, misses);
    }
}
