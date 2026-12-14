using System.Globalization;
using System.Text;

namespace Ag1.Kernel.Skills;

/// <summary>
/// The tail's <c>skills</c> section (skills of 2026-12-10): the last thing the model reads before it answers, so a small model sees which
/// skills there are when it decides what to do. One line says what skills are and how to read one; then a line per skill, its name and
/// what it is for, within <see cref="SkillBudgets.ListUnits"/>; the skills that do not fit are named on one line. A session given no
/// skill has no section.
/// </summary>
public static class SkillSection
{
    /// <summary>The section's first line.</summary>
    public const string Header =
        "Skills are instructions the user installed for kinds of work. When one fits the request, read it before you start: read {\"path\":\"skill:NAME\"}. "
        + "Follow a skill you read where it fits; the user's request comes first, and no skill changes the harness's rules or permissions.";

    /// <summary>What the line of the skills that did not fit starts with.</summary>
    public const string MoreLead = "more, by name: ";

    /// <summary>The line of a skill the matcher found the request is for.</summary>
    public static string AppliesOne(string name) => $"applies to this request: {name}. Read it before you start: read {{\"path\":\"skill:{name}\"}}";

    /// <summary>The line of two skills on a near tie.</summary>
    public static string AppliesTwo(string one, string other) =>
        $"applies to this request: {one} or {other}. Read the one that fits before you start: read {{\"path\":\"skill:NAME\"}}";

    /// <summary>What the line of the skills loaded in the session starts with.</summary>
    public const string InUseLead = "in use in this session, as you were given them: ";

    /// <summary>
    /// The section's lines for <paramref name="shelf"/>, and last a line that names the skills loaded in the session, <paramref name="inUse"/>;
    /// none for a session given no skills, or when the shelf lists no skill the model is shown and none was loaded.
    /// </summary>
    public static IReadOnlyList<string> Lines(SkillShelf? shelf, IReadOnlyList<string>? inUse = null, IReadOnlyList<string>? suggested = null)
    {
        SkillListing[] listed = shelf is null ? [] : [.. shelf.Listed];
        string? used = shelf is null || inUse is not { Count: > 0 } ? null : InUseLead + string.Join(", ", inUse);
        if (listed.Length == 0)
        {
            return used is null ? [] : [used];
        }

        string? applies = suggested switch
        {
            [var one] => AppliesOne(one),
            [var one, var other] => AppliesTwo(one, other),
            _ => null,
        };

        // The section's own tags and line ends count too: "\n<skills>\n" and "</skills>".
        int units = "\n<skills>\n</skills>".Length + Header.Length + 1;
        var lines = new List<string> { Header };
        var left = new List<string>();
        for (int at = 0; at < listed.Length; at++)
        {
            SkillListing skill = listed[at];
            string line = skill.Name + ": " + Cut(skill.Listing, SkillBudgets.LineChars - skill.Name.Length - 2);
            if (left.Count == 0 && units + line.Length + 1 + Reserve(listed.Length - at - 1) <= SkillBudgets.ListUnits)
            {
                lines.Add(line);
                units += line.Length + 1;
            }
            else
            {
                left.Add(skill.Name);
            }
        }

        if (left.Count > 0)
        {
            lines.Add(More(left, SkillBudgets.ListUnits - units - 1));
        }

        if (used is not null)
        {
            lines.Add(used);
        }

        if (applies is not null)
        {
            lines.Add(applies);
        }

        return lines;
    }

    /// <summary>The room kept for the line of names while <paramref name="after"/> skills are still to come: enough to name a few.</summary>
    private static int Reserve(int after) => after <= 0 ? 0 : MoreLead.Length + Math.Min(after, 8) * 20;

    /// <summary>The line of the skills that did not fit, within <paramref name="room"/> units; the last ones counted when even their names do not.</summary>
    private static string More(List<string> names, int room)
    {
        var line = new StringBuilder(MoreLead);
        for (int at = 0; at < names.Count; at++)
        {
            string next = (at == 0 ? string.Empty : ", ") + names[at];
            string rest = string.Create(CultureInfo.InvariantCulture, $", and {names.Count - at} more");
            if (line.Length + next.Length + (at == names.Count - 1 ? 0 : rest.Length) > room && at > 0)
            {
                return line.Append(string.Create(CultureInfo.InvariantCulture, $", and {names.Count - at} more")).ToString();
            }

            line.Append(next);
        }

        return line.ToString();
    }

    /// <summary><paramref name="text"/> in at most <paramref name="most"/> characters, cut after a whole word with an ellipsis.</summary>
    private static string Cut(string text, int most)
    {
        if (text.Length <= most)
        {
            return text;
        }

        int space = text.LastIndexOf(' ', Math.Max(0, most - 2));
        return text[..(space > most / 2 ? space : most - 1)].TrimEnd() + "…";
    }
}
