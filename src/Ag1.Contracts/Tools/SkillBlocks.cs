using System.Globalization;

namespace Ag1.Contracts.Tools;

/// <summary>
/// A skill the owner invoked with <c>/name</c> (skills of 2026-12-10), as the Host places it in the prompt a turn journals: after the
/// owner's words, a block that states its own length, <c>&lt;invoked-skill chars="N"&gt;</c>, a line feed, exactly N characters of the
/// skill's text as a read of it would give it (its JSON), a line feed, <c>&lt;/invoked-skill&gt;</c>. Since the length is stated, nothing
/// in the skill can end its block early. The Kernel gives the model each block in the skill's frame, as the owner's; a client shows the
/// owner's words, and the skill by its name.
/// </summary>
public static class SkillBlocks
{
    /// <summary>What a block starts with, at the start of a line.</summary>
    public const string Opening = "<invoked-skill chars=\"";

    /// <summary>What ends a block, right after its stated characters.</summary>
    public const string Closing = "\n</invoked-skill>";

    /// <summary>The block of a skill whose text, as a read gives it, is <paramref name="data"/> (JSON).</summary>
    public static string Block(string data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return string.Create(CultureInfo.InvariantCulture, $"{Opening}{data.Length}\">\n{data}{Closing}");
    }
}
