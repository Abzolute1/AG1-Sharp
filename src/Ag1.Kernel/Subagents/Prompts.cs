using System.Text;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Subagents;

/// <summary>
/// A child's first prompt (plan revision 52, T4, T10): the task, then the parent's references, never its
/// conversation; for a resumed run, what the earlier runs checkpointed, labelled historical.
/// </summary>
internal static class Prompts
{
    private const int MostReferences = 20;

    public static string First(TaskCall call, SessionRecord parent, IReadOnlyList<string>? history = null, bool checker = false)
    {
        var text = new StringBuilder();
        text.Append(call.Prompt.Trim()).Append("\n\n");
        text.Append(checker
            ? "You are a subagent that checks finished work: you can read the workspace and run its checks; you change nothing.\n"
            : call.Profile == Contracts.Events.SubagentProfile.Explore
            ? "You are a subagent that explores: you can read the workspace and run read-only commands; you change nothing.\n"
            : "You are a subagent that implements: you can change the workspace and run checks.\n");
        if (!checker && call.Profile == Contracts.Events.SubagentProfile.Implement && call.Writes is { IsWhole: false } claims)
        {
            // Other subagents may be changing other files at the same time (parallel subagents of 2026-12-03).
            text.Append("You may change only these paths: ").Append(claims).Append(".\n");
        }
        text.Append("End with your answer as plain text: it is your result.\n");
        TaskEntry[] open = [.. parent.Cognition.Entries.Where(static entry => entry.Status == TaskEntryStatus.Active).Take(MostReferences)];
        // A goal that works an accepted plan sets no focus, as task_state is not shown to it (2026-12-10): its objective is the goal's.
        if ((parent.Cognition.Focus.Objective ?? (Sessions.ShownTools.Follows(parent) ? parent.ActiveGoal!.Started.Objective : null)) is { } objective)
        {
            text.Append("\nThe parent's objective: ").Append(objective).Append('\n');
        }

        if (open.Length > 0)
        {
            text.Append("\nThe parent's open task state, by reference:\n");
            foreach (TaskEntry entry in open)
            {
                text.Append("- ").Append(Domain.Ids.TypedId.Format(entry.Id)).Append(" (").Append(entry.Kind.ToString().ToLowerInvariant()).Append("): ").Append(entry.Statement);
                text.Append(entry.Sources.Count == 0 ? string.Empty : " [" + string.Join(", ", entry.Sources) + "]").Append('\n');
            }
        }

        if (history is { Count: > 0 })
        {
            text.Append("\nHistorical: found by an earlier run of this subagent, which was interrupted; check it before relying on it.\n");
            foreach (string line in history)
            {
                text.Append("- ").Append(line).Append('\n');
            }
        }

        return text.ToString();
    }
}
