using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;

namespace Ag1.Kernel.Skills;

/// <summary>
/// What a turn's start records of skills (skills of 2026-12-10): each skill the owner invoked in the prompt, trigger <c>owner</c>; and, for
/// a turn the owner started, the skills the matcher finds the request is for, leaving out those already in use. A turn in which the owner
/// started a skill with <c>/name</c> is not matched, nor one the harness starts to carry a goal on; a goal's first turn is matched on its
/// statement.
/// </summary>
internal static class SkillTurn
{
    /// <summary>The events of a turn that starts with <paramref name="prompt"/>; none for a session given no skills.</summary>
    public static IEnumerable<EventPayload> Events(string prompt, SkillShelf? shelf, bool harnessTurn, IReadOnlyList<string> inUse)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        if (shelf is null)
        {
            return [];
        }

        EventPayload[] loads = [.. SkillPrompt.Loads(prompt, framed: true)];

        // A turn in which the owner started a skill by name is not told to read another before it starts (2026-12-11): the owner chose
        // the skill for this request, and the matcher, which left that one out, found the next best on the same words (in the trial of
        // candidate 5bb57a4, /debugging on failing tests was told "applies to this request: strengthen-tests").
        if (harnessTurn || loads.Length > 0)
        {
            return loads;
        }

        IReadOnlyList<string> suggested = SkillMatcher.Suggest(shelf, OwnerWords(prompt), inUse);
        return suggested.Count == 0 ? [] : [new SkillSuggested(suggested)];
    }

    /// <summary>The owner's own words: the prompt before the first block the Host placed after them.</summary>
    private static string OwnerWords(string prompt)
    {
        int end = prompt.Length;
        foreach (string opening in (ReadOnlySpan<string>)[SkillBlocks.Opening, AttachedFileBlocks.Lead, AttachedFileBlocks.Opening])
        {
            int at = prompt.IndexOf("\n" + opening, StringComparison.Ordinal);
            end = at >= 0 ? Math.Min(end, at) : end;
        }

        return prompt[..end];
    }
}
