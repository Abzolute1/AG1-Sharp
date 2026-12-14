using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The <c>&lt;plan&gt;</c> section of the request tail (2026-12-10). While a goal is planned: how to draft, how much of each
/// specification file the goal has read, and the draft, one line a step, so the plan stays in view whatever the context archived.
/// A goal without a plan has no section.
/// </summary>
internal static class PlanTail
{
    /// <summary>
    /// The longest a step's text is shown in the index; the whole of it is in <c>op list</c>. The same length as a step's to-do title, so a
    /// title copied from either is the same text (2026-12-12).
    /// </summary>
    public const int MaxStepText = PlanProgress.MaxItemText;

    /// <summary>The instruction while the draft is being written.</summary>
    public const string Drafting =
        "Draft the plan here as you read: submit_plan op add (text, produces, check, after, spec), several steps at once with items; op update "
        + "or op cancel to change one. Send op submit with a title when every step is in; nothing changes the workspace until the user accepts.";

    /// <summary>The line while the owner is asked.</summary>
    public const string Waiting = "The plan is with the user; wait for their answer.";

    /// <summary>The section's lines for the goal of <paramref name="record"/>; none for a goal without a plan.</summary>
    public static async Task<IReadOnlyList<string>> LinesAsync(SessionRecord record, IBlobStore blobs, ReadCoverage coverage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(coverage);
        if (record.ActiveGoal is { Phase: GoalPhase.Executing or GoalPhase.Verifying } working && PlanProgress.Of(working, record.Cognition) is { } progress)
        {
            return Executing(progress);
        }

        if (record.ActiveGoal is not { Phase: GoalPhase.Planning or GoalPhase.PlanSubmitted } goal)
        {
            return [];
        }

        var lines = new List<string> { goal.Phase == GoalPhase.Planning ? Drafting : Waiting };
        if (goal.Phase == GoalPhase.Planning && goal.Plan.Rejection is { } rejection)
        {
            lines.Add(Rejected(rejection));
        }

        foreach (GoalSpecFile spec in goal.Started.Specs ?? [])
        {
            (IReadOnlyList<(int First, int Last)> read, _) = await coverage.ReadAsync(record, blobs, spec.Path, spec.Sha256, cancellationToken).ConfigureAwait(false);
            lines.Add(Coverage(spec, ReadCoverage.Missing(read, 1, spec.Lines)));
        }

        PlanDocument draft = goal.Plan.Draft;
        lines.Add(draft.Steps.Count == 0
            ? "draft: no steps yet"
            : string.Create(CultureInfo.InvariantCulture, $"draft{(draft.Title is { } title ? " \"" + title + "\"" : string.Empty)}: {draft.Steps.Count} steps"));
        lines.AddRange(draft.Steps.Select(Index));
        lines.AddRange(draft.Decisions.Select(static decision => $"{decision.Id} {decision.Text}"));
        return lines;
    }

    /// <summary>The line after the plan put to the owner was not accepted: what the owner said, or why not.</summary>
    public static string Rejected(string rejection)
    {
        ArgumentNullException.ThrowIfNull(rejection);
        return rejection.Length == 0
            ? "the user rejected the plan without a word: revise what you think they would change, then send op submit again"
            : rejection.StartsWith(PlanSubmission.OwnerSaid, StringComparison.Ordinal)
                ? "the user rejected the plan; " + rejection + " | revise the draft for it, then send op submit again"
                : "the plan was not accepted: " + rejection;
    }

    /// <summary>The line when no step is open.</summary>
    public const string AllDone = "every step is done: finish the goal as the <goal> section says";

    /// <summary>
    /// The section while an accepted plan is worked: how far it has come, the step to work now in whole, the next steps in short, and
    /// the decisions the steps share. The other steps are on the todo list.
    /// </summary>
    public static IReadOnlyList<string> Executing(PlanProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        PlanDocument plan = progress.Plan;
        var lines = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture, $"plan{(plan.Title is { } title ? " \"" + title + "\"" : string.Empty)}{(progress.Version > 1 ? $" (version {progress.Version})" : string.Empty)}: {progress.Count()}"),
            progress.Current is { } now ? "now: " + progress.Now(now) : AllDone,
        };
        lines.AddRange(Boundaries(progress));
        lines.AddRange(progress.Next.Select(static step => "then: " + PlanProgress.ItemText(step)));
        lines.AddRange(plan.Decisions.Select(static decision => $"{decision.Id} {decision.Text}"));
        return lines;
    }

    /// <summary>How many failed runs of a step's check since it last passed bring the advice to stop and look (2026-12-10).</summary>
    public const int FailuresToStop = 3;

    /// <summary>
    /// The lines at a boundary of the work (2026-12-10): after <see cref="FailuresToStop"/> failed runs of the step's check, to stop and find
    /// the cause, or revise the step; and when the step now begins a group after another group is done, to look back before going on.
    /// </summary>
    public static IReadOnlyList<string> Boundaries(PlanProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var lines = new List<string>();
        if (progress.Current is { } now && progress.Failures(now.Id) is >= FailuresToStop and var failed)
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"stop: {now.Id}'s check has failed {failed} times since it last passed. Change nothing more until you know why: read what the check printed and the step's spec lines, then fix the cause; if the step itself is wrong, revise it with submit_plan op update and a reason, which the user sees"));
        }

        if (progress.Finished() is { } finished && progress.Current is { Group: { } next } first)
        {
            lines.Add($"group {finished.Group} is done ({string.Join(", ", finished.Steps)}); {first.Id} begins group {next}: before it, read again what group {next}'s steps cite of the specification and what group {finished.Group} made that they use");
        }

        return lines;
    }

    /// <summary>How much of <paramref name="spec"/> the goal has read: whole, or the ranges still to read.</summary>
    public static string Coverage(GoalSpecFile spec, IReadOnlyList<(int First, int Last)> missing)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(missing);
        if (missing.Count == 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"spec {spec.Path}: read whole ({spec.Lines} lines)");
        }

        int unread = missing.Sum(static range => range.Last - range.First + 1);
        string ranges = string.Join(", ", missing.Take(6).Select(static range => range.First == range.Last
            ? range.First.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{range.First}-{range.Last}"))) + (missing.Count > 6 ? ", ..." : string.Empty);
        return string.Create(CultureInfo.InvariantCulture, $"spec {spec.Path}: {spec.Lines - unread} of {spec.Lines} lines read; still to read: {ranges}");
    }

    /// <summary>One step of the draft in a line: id, group, text, what it produces, what it is after, and what it lacks.</summary>
    public static string Index(PlanStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var line = new StringBuilder(step.Id).Append(' ');
        if (step.Group is { } group)
        {
            line.Append('[').Append(group).Append("] ");
        }

        line.Append(step.Text.Length <= MaxStepText ? step.Text : step.Text[..MaxStepText] + "…");
        if (step.Produces.Count > 0)
        {
            line.Append(" | makes ").Append(string.Join(", ", step.Produces));
        }

        if (step.After.Count > 0)
        {
            line.Append(" | after ").Append(string.Join(", ", step.After));
        }

        if (step.Check is null && step.Verifier is null)
        {
            line.Append(" | no check yet");
        }

        return line.ToString();
    }
}
