using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// What the composer's <c>/</c> menu offers (skills of 2026-12-10): while the message is a <c>/</c> and the start of a name, with no space
/// yet, the skills the owner may invoke that the Host gives a model now, those whose name starts with what is typed first and then those
/// that hold it, each in name order. Choosing one makes the message <c>/name </c>, for the owner to write what the skill is for; the
/// message is sent as typed, and the Host decides what <c>/name</c> means.
/// </summary>
public static class SlashChoices
{
    /// <summary>The most choices the menu shows.</summary>
    public const int Shown = 8;

    /// <summary>
    /// The typed part of a name when <paramref name="text"/> is a <c>/</c> and a name begun, with nothing after it; null when the menu
    /// should not show.
    /// </summary>
    public static string? Typed(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0 || text[0] != '/')
        {
            return null;
        }

        string typed = text[1..];
        return typed.All(static one => char.IsAsciiLetterLower(one) || char.IsAsciiDigit(one) || one == '-') ? typed : null;
    }

    /// <summary>The choices of <paramref name="skills"/> for <paramref name="text"/>; empty when the menu should not show.</summary>
    public static IReadOnlyList<SkillSummaryBody> Of(IReadOnlyList<SkillSummaryBody> skills, string text)
    {
        ArgumentNullException.ThrowIfNull(skills);
        if (Typed(text) is not { } typed)
        {
            return [];
        }

        SkillSummaryBody[] usable = [.. skills.Where(static skill => skill.UserInvocable && string.Equals(skill.State, SkillMethods.Enabled, StringComparison.Ordinal))];
        return
        [
            .. usable.Where(skill => skill.Name.StartsWith(typed, StringComparison.Ordinal)).OrderBy(static skill => skill.Name, StringComparer.Ordinal)
                .Concat(usable.Where(skill => !skill.Name.StartsWith(typed, StringComparison.Ordinal) && skill.Name.Contains(typed, StringComparison.Ordinal)).OrderBy(static skill => skill.Name, StringComparer.Ordinal))
                .Take(Shown),
        ];
    }

    /// <summary>The message once <paramref name="skill"/> is chosen.</summary>
    public static string Chosen(SkillSummaryBody skill)
    {
        ArgumentNullException.ThrowIfNull(skill);
        return "/" + skill.Name + " ";
    }
}
