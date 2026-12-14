using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;

namespace Ag1.Kernel.Review;

/// <summary>
/// A reviewer's opening message (2026-12-10): the reviewer's instructions, the goal exactly as its start recorded it, and what the earlier
/// reviews of the goal left. Nothing of the session's conversation: the reviewer judges the work with eyes that did not write it.
/// </summary>
internal static class ReviewPrompt
{
    /// <summary>
    /// What a reviewer is told. Its shell runs in the read-only tier, where Node calls a module (<c>node -e</c>), loads an ES module
    /// (<c>import()</c>) and runs <c>node --test</c>, and a write is refused (the probe of 2026-12-10).
    /// </summary>
    public const string Instructions =
        """
        You review finished work you did not write, against the goal below exactly as it was recorded. Its build and tests already passed, so do not run the test suite again: exercise the work. Call the functions and run the programs the goal names (for Node: node -e "import('./path.js').then(m => console.log(Object.keys(m)))"), and compare what comes back with the goal's words: names that must be exported, output formats, headings, messages, error lines. Read the code where running is not possible. The workspace is read-only to you; a failure caused only by that is not a finding.
        When done, call verdict. Each finding and each checked entry gives: requirement, the goal's words copied exactly, and requirementAt, where they stand (goal, or path:line of a file the goal names); evidence, the work's words copied exactly, and evidenceAt, where they stand (path:line, or command with the command as you ran it). A finding adds difference: one sentence on how they differ. To show something missing, quote the output line that shows it, such as undefined. Copy, never paraphrase: every quote is checked. A verdict without findings passes only with at least five checked entries, and with each criterion quoted (requirementAt goal) by one of them.
        """;

    /// <summary>
    /// What a review is, as a goal pins it and its receipts name their argument vector: the digest of the instructions and the limits. A
    /// change of either is a review other than the one a goal pinned.
    /// </summary>
    public static Ag1.Domain.Primitives.Sha256Digest Digest { get; } = Ag1.Domain.Primitives.Sha256Digest.Compute(Encoding.UTF8.GetBytes(string.Create(
        CultureInfo.InvariantCulture,
        $"{Instructions}\nrequests {ReviewRun.MostRequests}; minutes {ReviewRun.MostMinutes}; verdict calls {VerdictDesk.MostCalls}; checked {ReviewVerdict.FewestChecked}")));

    /// <summary>The opening message of the review of <paramref name="goal"/>, with <paramref name="rounds"/> from its earlier reviews.</summary>
    public static string First(GoalStarted goal, string rounds)
    {
        ArgumentNullException.ThrowIfNull(goal);
        var text = new StringBuilder(Instructions).Append("\n\nThe goal.\nObjective:\n").Append(goal.Objective).Append('\n');
        for (int index = 0; index < goal.Criteria.Count; index++)
        {
            text.Append(index == 0 ? "Criteria:\n" : string.Empty).Append(CultureInfo.InvariantCulture, $"{index + 1}. ").Append(goal.Criteria[index]).Append('\n');
        }

        foreach (GoalRequirement requirement in goal.Requirements ?? [])
        {
            text.Append("Requirement ").Append(requirement.Id).Append(": ").Append(requirement.Text).Append('\n');
        }

        return text.Append(rounds).ToString();
    }

    /// <summary>The one reminder a reviewer that ended its answer without a verdict is given.</summary>
    public const string Remind =
        "[From the harness] The review ended without a verdict, and a review without one fails. Call verdict now with what you found and what you checked, quoting as the instructions say.";
}
