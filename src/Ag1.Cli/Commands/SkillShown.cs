using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ag1.Contracts.Tools;

namespace Ag1.Cli.Commands;

/// <summary>
/// A prompt that invoked a skill, as <c>ag1s session read</c> shows it (skills of 2026-12-10): the owner's words, and for each skill the
/// Host placed after them, one line that names it and how much of it the model was given, in place of its text. A block cut by the
/// length the read gives is named as cut.
/// </summary>
internal static partial class SkillShown
{
    /// <summary><paramref name="prompt"/> with each skill block shown as its line.</summary>
    public static string Prompt(string prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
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
            text.Append(prompt, at, header.Index - at);
            if (chars > prompt.Length - start)
            {
                return text.Append("[skill invoked; the prompt is cut before its end]").ToString();
            }

            text.Append(Line(prompt.Substring(start, chars)));
            at = Math.Min(prompt.Length, start + chars + SkillBlocks.Closing.Length);
        }

        return text.Append(prompt, at, prompt.Length - at).ToString();
    }

    private static string Line(string data)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(data);
            JsonElement root = document.RootElement;
            string name = root.TryGetProperty("skill", out JsonElement skill) ? skill.GetString() ?? "?" : "?";
            int lines = root.TryGetProperty("lineCount", out JsonElement count) && count.TryGetInt32(out int given) ? given : 0;
            int total = root.TryGetProperty("totalLines", out JsonElement all) && all.TryGetInt32(out int whole) ? whole : lines;
            return string.Create(CultureInfo.InvariantCulture, $"[skill {name} invoked with /{name}: {lines} of its {total} lines given to the model]");
        }
        catch (JsonException)
        {
            return "[skill block that is not well formed]";
        }
    }

    [GeneratedRegex("""(?<=\A|\n)<invoked-skill chars="(?<chars>[0-9]{1,7})">\n""", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Header();
}
