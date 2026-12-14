using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Skills;

/// <summary>
/// The skills the owner invoked in a prompt (skills of 2026-12-10, <see cref="SkillBlocks"/>). When the prompt becomes the owner's
/// message, live and when the history is rebuilt alike, each well-formed block is given in the skill's frame, as one the owner invoked;
/// a session given no skills, a subagent's, is given the block as the text it is. The turn that starts with the prompt records each with
/// <c>skill.loaded</c>, trigger <c>owner</c>.
/// </summary>
internal static partial class SkillPrompt
{
    /// <summary>The prompt as the model is given it: each well-formed block in its frame when <paramref name="framed"/>.</summary>
    public static string Framed(string prompt, bool framed)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        if (!framed || !prompt.Contains(SkillBlocks.Opening, StringComparison.Ordinal))
        {
            return prompt;
        }

        var text = new StringBuilder(prompt.Length + 512);
        int at = 0;
        foreach ((int start, int end, SkillText skill) in Blocks(prompt))
        {
            text.Append(prompt, at, start - at).Append(SkillFrame.Render(skill, invoked: true));
            at = end;
        }

        return at == 0 ? prompt : text.Append(prompt, at, prompt.Length - at).ToString();
    }

    /// <summary>The events that record the skills the owner invoked in <paramref name="prompt"/>; none when the session is given no skills.</summary>
    public static IEnumerable<EventPayload> Loads(string prompt, bool framed) =>
        framed && prompt.Contains(SkillBlocks.Opening, StringComparison.Ordinal)
            ? Blocks(prompt).Where(static block => Sha256Digest.TryParse(block.Skill.Digest, out _))
                .Select(static block => (EventPayload)new SkillLoaded(block.Skill.Name, SkillTriggers.Owner, Sha256Digest.Parse(block.Skill.Digest), block.Skill.Bytes, File: block.Skill.File))
            : [];

    /// <summary>Each well-formed block of <paramref name="prompt"/>: where it starts and ends, and the skill's text it holds.</summary>
    private static IEnumerable<(int Start, int End, SkillText Skill)> Blocks(string prompt)
    {
        int at = 0;
        foreach (Match header in Header().Matches(prompt))
        {
            int start = header.Index + header.Length;
            if (header.Index < at
                || !int.TryParse(header.Groups["chars"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int chars)
                || chars > prompt.Length - start
                || string.CompareOrdinal(prompt, start + chars, SkillBlocks.Closing, 0, SkillBlocks.Closing.Length) != 0
                || Read(prompt.Substring(start, chars)) is not { } skill)
            {
                continue;
            }

            at = start + chars + SkillBlocks.Closing.Length;
            yield return (header.Index, at, skill);
        }
    }

    private static SkillText? Read(string data)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(data);
            return SkillText.FromJson(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [GeneratedRegex("""(?<=\A|\n)<invoked-skill chars="(?<chars>[0-9]{1,7})">\n""", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Header();
}
