namespace Ag1.Kernel.Skills;

/// <summary>
/// The limits of skills in a session's context, in one place (skills of 2026-12-10), so that a supervised run's numbers can tune them.
/// </summary>
public static class SkillBudgets
{
    /// <summary>The most tokens the tail's list of skills takes, by the estimate the compiler uses: about 800.</summary>
    public const int ListTokens = 800;

    /// <summary>The UTF-16 units the list takes at most: the estimate counts three to a token.</summary>
    public const int ListUnits = ListTokens * 3;

    /// <summary>The most characters one skill's line in the list has; a longer one is cut at a word.</summary>
    public const int LineChars = 300;

    /// <summary>The most bytes of a skill's text one read or one invocation gives: 16 KiB; the rest is read on by offset.</summary>
    public const int ReadBytes = 16 * 1024;

    /// <summary>The share of the working target loaded skills may keep in view: an eighth.</summary>
    public const int PinShare = 8;
}
