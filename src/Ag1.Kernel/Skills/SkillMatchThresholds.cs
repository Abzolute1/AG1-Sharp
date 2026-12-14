namespace Ag1.Kernel.Skills;

/// <summary>
/// The matcher's thresholds, in one place (skills of 2026-12-10), so that the supervised run's numbers can tune them; the corpus test
/// reports the precision and recall they give.
/// </summary>
public static class SkillMatchThresholds
{
    /// <summary>The least score a skill is suggested at.</summary>
    public const double MinScore = 2.5;

    /// <summary>The fewest words the request and the skill must share.</summary>
    public const int MinWords = 2;

    /// <summary>
    /// The fewest skills a word's rarity is counted among. A shelf of one or two skills, as a fresh installation has with its bundled skills
    /// alone, would otherwise score every shared word near log 2 and suggest nothing; counted among this many, a word only that skill has
    /// scores as it would on a shelf of this size, and <see cref="MinWords"/> still asks for two shared words.
    /// </summary>
    public const int MinShelf = 4;

    /// <summary>How close to the best the second must score to be suggested with it: a near tie.</summary>
    public const double NearTie = 0.9;
}
