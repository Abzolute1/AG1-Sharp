using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ag1.Kernel.Skills;

/// <summary>
/// The arguments the owner gave with <c>/name</c>, put into a skill's text as Claude Code does (skills of 2026-12-10): <c>$ARGUMENTS</c>
/// is all of them as typed, <c>$ARGUMENTS[N]</c> and <c>$N</c> the Nth from 0, split as a shell would with quotes keeping words together,
/// and <c>$name</c> the one the skill's <c>arguments</c> field names in that place. One that was not given is empty. Nothing is run.
/// </summary>
public static partial class SkillArguments
{
    /// <summary><paramref name="text"/> with <paramref name="given"/> put in; <paramref name="names"/> are the skill's argument names.</summary>
    public static string Apply(string text, string given, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(given);
        ArgumentNullException.ThrowIfNull(names);
        if (!text.Contains('$', StringComparison.Ordinal))
        {
            return text;
        }

        IReadOnlyList<string> words = Split(given);
        string At(int index) => index < words.Count ? words[index] : string.Empty;
        return Placeholder().Replace(text, match =>
        {
            if (match.Groups["all"].Success)
            {
                return match.Groups["index"].Success ? At(int.Parse(match.Groups["index"].ValueSpan, CultureInfo.InvariantCulture)) : given.Trim();
            }

            if (match.Groups["digit"].Success)
            {
                return At(int.Parse(match.Groups["digit"].ValueSpan, CultureInfo.InvariantCulture));
            }

            int named = IndexOf(names, match.Groups["name"].Value);
            return named < 0 ? match.Value : At(named);
        });
    }

    /// <summary>The words of <paramref name="given"/> as a shell splits them: on spaces, a quoted stretch kept whole, the quotes dropped.</summary>
    public static IReadOnlyList<string> Split(string given)
    {
        ArgumentNullException.ThrowIfNull(given);
        var words = new List<string>();
        var word = new StringBuilder();
        char? quote = null;
        bool any = false;
        foreach (char one in given)
        {
            if (quote is { } open)
            {
                if (one == open)
                {
                    quote = null;
                }
                else
                {
                    word.Append(one);
                }
            }
            else if (one is '"' or '\'')
            {
                quote = one;
                any = true;
            }
            else if (char.IsWhiteSpace(one))
            {
                if (any || word.Length > 0)
                {
                    words.Add(word.ToString());
                }

                word.Clear();
                any = false;
            }
            else
            {
                word.Append(one);
            }
        }

        if (any || word.Length > 0)
        {
            words.Add(word.ToString());
        }

        return words;
    }

    private static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (int at = 0; at < names.Count; at++)
        {
            if (string.Equals(names[at], name, StringComparison.Ordinal))
            {
                return at;
            }
        }

        return -1;
    }

    [GeneratedRegex(@"\$(?:(?<all>ARGUMENTS)(?:\[(?<index>[0-9]{1,3})\])?|(?<digit>[0-9])(?![0-9])|(?<name>[A-Za-z_][A-Za-z0-9_]*))", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Placeholder();
}
