using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Kernel.Skills;

namespace Ag1.Host.Skills;

/// <summary>
/// The owner's <c>/name</c> (skills of 2026-12-10): a prompt of the owner's that starts with a slash and the name of an installed skill
/// invokes it. The skill's instructions, with the arguments the owner typed after its name put in, are placed after the owner's words in a
/// block the Kernel gives the model in the skill's frame, as the owner's; the prompt the turn journals holds it, so a replay is exact. A
/// slash and a name that is no skill's is left as the owner typed it; a skill that is not served now is refused in words, and nothing is
/// sent. No prompt may hold such a block of its own. A goal's objective invokes a skill by the same rules (2026-12-11).
/// </summary>
internal static class SkillPrompts
{
    /// <summary><paramref name="prompt"/> with the skill it invokes placed; as it is when it invokes none.</summary>
    /// <exception cref="Ag1Exception">The prompt holds a block of its own, or invokes a skill that is not served or not the owner's to invoke.</exception>
    public static string Place(SkillLibrary? library, bool owner, string prompt, Domain.Ids.SessionId? session = null) =>
        Invoked(library, owner, prompt, session) is { } block ? prompt.TrimEnd() + "\n\n" + block : prompt;

    /// <summary>
    /// The block of the skill <paramref name="prompt"/> invokes, by the rules <see cref="Place"/> follows; null when it invokes none. A goal's
    /// objective is read so (2026-12-11): the block goes to the model once, in the goal's opening message, and the objective the goal keeps
    /// stays the owner's words.
    /// </summary>
    /// <exception cref="Ag1Exception">The prompt holds a block of its own, or invokes a skill that is not served or not the owner's to invoke.</exception>
    public static string? Invoked(SkillLibrary? library, bool owner, string prompt, Domain.Ids.SessionId? session = null)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        if (prompt.StartsWith(SkillBlocks.Opening, StringComparison.Ordinal) || prompt.Contains("\n" + SkillBlocks.Opening, StringComparison.Ordinal))
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, "A message cannot hold an invoked-skill block of its own; invoke a skill with /name.");
        }

        string typed = prompt.TrimStart();
        if (library is null || !owner || !typed.StartsWith('/'))
        {
            return null;
        }

        int end = typed.IndexOfAny([' ', '\t', '\r', '\n']);
        string name = end < 0 ? typed[1..] : typed[1..end];
        if (!SkillName.IsValid(name))
        {
            return null;
        }

        SkillLookup found = library.Shelves.Served(name, null, owner: true, session);
        switch (found.State)
        {
            case SkillLookupState.Unknown:
                return null;
            case SkillLookupState.Served:
                break;
            default:
                throw new Ag1Exception(ErrorCodes.SkillRefused, Refusal(found));
        }

        SkillDocument skill = SkillDocument.Parse(name, found.Bytes.Span, out _)!;
        if (!skill.UserInvocable)
        {
            throw new Ag1Exception(ErrorCodes.SkillRefused, $"/{name} is not a skill you invoke: its user-invocable is false, so the model reads it when it applies.");
        }

        SkillText text = SkillText.Serve(found, offset: null, limit: null);
        string given = end < 0 ? string.Empty : typed[end..].Trim();
        text = text with { Text = SkillArguments.Apply(text.Text, given, skill.Arguments) };
        return SkillBlocks.Block(text.ToJson().GetRawText());
    }

    /// <summary>Why a skill the owner invoked is not served, in the owner's words.</summary>
    private static string Refusal(SkillLookup found) => found.State switch
    {
        SkillLookupState.Disabled => $"The skill {found.Name} is not enabled. Enable it with 'ag1s skill enable {found.Name}', then send the message again.",
        SkillLookupState.Changed => $"The skill {found.Name} changed after you enabled it, so it is not used. Look at it with 'ag1s skill show {found.Name}' and enable it again.",
        _ => $"The skill {found.Name} cannot be used: {found.Problem}.",
    };
}
