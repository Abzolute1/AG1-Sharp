using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Contracts.Tools;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A prompt that started a skill with <c>/name</c> is journaled with the skill's whole text after the owner's words, in an invoked-skill
/// block (<see cref="SkillBlocks"/>), and so is a goal's opening message, after the goal's statement (2026-12-11). The owner's message shows
/// the owner's words: each block is left out, the skill is named by the turn's "Using skill" line, and its text is nowhere in the message.
/// A block the Host cut short is left out from its start.
/// </summary>
internal static partial class InvokedSkill
{
    /// <summary><paramref name="prompt"/> without the invoked-skill blocks the Host placed in it; as it is when it holds none.</summary>
    public static string OwnerWords(string prompt)
    {
        if (!prompt.Contains(SkillBlocks.Opening, StringComparison.Ordinal))
        {
            return prompt;
        }

        var text = new StringBuilder(prompt.Length);
        int at = 0;
        foreach (Match header in Header().Matches(prompt))
        {
            if (header.Index < at)
            {
                continue;
            }

            int start = header.Index + header.Length;
            int chars = int.Parse(header.Groups["chars"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
            // What follows the stated characters is the closing, or as much of it as the Host's read left.
            bool cut = chars > prompt.Length - start;
            int follows = cut ? 0 : Math.Min(SkillBlocks.Closing.Length, prompt.Length - start - chars);
            bool whole = !cut && string.CompareOrdinal(prompt, start + chars, SkillBlocks.Closing, 0, follows) == 0
                && (follows == SkillBlocks.Closing.Length || start + chars + follows == prompt.Length);
            if (!cut && !whole)
            {
                // Not a block the Host wrote: the owner's own words, kept.
                continue;
            }

            // The Host put the block after the words, a blank line between: the words end where they did.
            text.Append(prompt, at, header.Index - at);
            TrimEnd(text);
            at = whole ? Math.Min(prompt.Length, start + chars + SkillBlocks.Closing.Length) : prompt.Length;
        }

        return text.Append(prompt, at, prompt.Length - at).ToString();
    }

    private static void TrimEnd(StringBuilder text)
    {
        int end = text.Length;
        while (end > 0 && char.IsWhiteSpace(text[end - 1]))
        {
            end--;
        }

        text.Length = end;
    }

    [GeneratedRegex("""(?<=\A|\n)<invoked-skill chars="(?<chars>[0-9]{1,7})">\n""", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Header();
}
