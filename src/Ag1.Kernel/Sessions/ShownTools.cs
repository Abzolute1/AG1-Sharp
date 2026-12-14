using Ag1.Contracts.Events;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// The tools a session's model is shown (row D-P8-102, plan revision 180): a plain chat gets the smallest list that does the work, and
/// the tools of long, checked work are shown once that work exists. A session that has had a goal is shown <see cref="GoalTools"/>
/// from then on, so the list changes at most once for it and never back; <c>submit_plan</c> only while its goal is planned or works an accepted plan, and
/// <see cref="ExecutionTools"/> once it is not, in the same change of the list; <c>task_state</c> not while a goal works an accepted plan
/// (2026-12-10), whose steps keep its place; and <c>submit_summary</c> never in the main list, since the harness's summary request offers it alone. Decided from the record when a
/// turn is admitted, so a restart shows the same list, and once more within a turn when its goal's plan is accepted in it
/// (<see cref="AfterAcceptance"/>). The catalog itself is unchanged: a recorded call of any tool is read back as
/// before, and a hidden tool the model names is refused in one line that says why (<see cref="Why"/>). Subagents keep their lists.
/// </summary>
internal static class ShownTools
{
    /// <summary>The tool that cites line ranges of files for the task state, memory and episodes.</summary>
    public const string SourceContext = "source_context";

    /// <summary>The tools shown once the session has had a goal: the verifier's receipts and completion, and the notes of long work.</summary>
    public static IReadOnlyList<string> GoalTools { get; } = [KernelTools.TaskState, KernelTools.Episode, SourceContext, KernelTools.Check, KernelTools.Complete];

    /// <summary>The tool that fetches a file from the web into the workspace.</summary>
    public const string WebDownload = "web_download";

    /// <summary>
    /// The tools shown once a goal's work has begun: a goal that is not being planned (2026-12-10). <c>web_download</c> changes the
    /// workspace, which planning may not, and gets an asset for work that builds something; a plain chat, whose list is kept the
    /// smallest, fetches text with <c>web_fetch</c>. It comes into the list as <c>submit_plan</c> leaves it.
    /// </summary>
    public static IReadOnlyList<string> ExecutionTools { get; } = [WebDownload];

    /// <summary>
    /// The tools hidden while a goal is planned (2026-12-10): nothing may change the workspace and nothing can be completed until the
    /// plan is accepted, so <c>write</c>, <c>edit</c> and <c>complete</c> only take room from the plan. They come back with
    /// <see cref="ExecutionTools"/>, in the same change of the list.
    /// </summary>
    public static IReadOnlyList<string> ChangeTools { get; } = ["write", "edit", KernelTools.Complete];

    private static readonly IReadOnlySet<string> None = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Nothing hidden: what a subagent and a session that shows every tool use.</summary>
    public static IReadOnlySet<string> Nothing => None;

    /// <summary>
    /// The tools hidden from the model of the session <paramref name="record"/> describes, or of the turn that starts a goal of
    /// <paramref name="starting"/> mode in it; none when <paramref name="options"/> show every tool.
    /// </summary>
    public static IReadOnlySet<string> Hidden(SessionRecord record, KernelOptions options, GoalMode? starting = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(options);
        if (options.ShowsEveryTool)
        {
            return None;
        }

        bool goal = starting is not null || record.Goal is not null;
        bool planned = starting is GoalMode.PlanFirst || (starting is null && record.ActiveGoal is { } active && GoalMachine.IsPlanned(active.Phase));
        var hidden = new HashSet<string>(StringComparer.Ordinal) { KernelTools.SubmitSummary };
        if (!goal)
        {
            hidden.UnionWith(GoalTools);
        }

        if (!planned && !Follows(record, starting))
        {
            hidden.Add(KernelTools.SubmitPlan);
        }

        if (!goal || planned)
        {
            hidden.UnionWith(ExecutionTools);
        }

        if (planned)
        {
            hidden.UnionWith(ChangeTools);
        }

        if (Follows(record, starting))
        {
            hidden.Add(KernelTools.TaskState);
        }

        return hidden;
    }

    /// <summary>
    /// Whether the session's goal works an accepted plan (2026-12-10): its steps and the todo list keep the goal's place, so
    /// <c>task_state</c>'s notes and focus are not shown; a turn that starts a goal has none yet.
    /// </summary>
    public static bool Follows(SessionRecord record, GoalMode? starting = null) =>
        starting is null && record.ActiveGoal is { Plan.Accepted: not null } goal && !GoalMachine.IsPlanned(goal.Phase);

    /// <summary>
    /// The tools to hide from the next request of a turn that began with <paramref name="shown"/> hidden, when its goal's plan has been
    /// accepted since (2026-12-11); null when the list stays as it is. A plan-first goal works its whole plan in the turn the plan is
    /// accepted in, which can last hours: on a list fixed at the turn's start the model was not shown write and edit, wrote its first
    /// file as text that never ran, and every file after through shell (the trial of candidate fe09a90). The list changes here once, at
    /// the acceptance, to the one a later turn would show, so the head is worded again once and the requests after it extend that one.
    /// </summary>
    public static IReadOnlySet<string>? AfterAcceptance(IReadOnlySet<string> shown, SessionRecord record, KernelOptions options)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(record);
        return ChangeTools.Any(shown.Contains) && Follows(record) && Hidden(record, options) is var hidden && !Same(hidden, shown) ? hidden : null;
    }

    /// <summary>
    /// Whether <paramref name="tool"/>, hidden when the turn began because the goal was planned, may run now that its plan is accepted
    /// (2026-12-10): a call in the very answer the acceptance came in, before the next request shows the tools of the work.
    /// </summary>
    public static bool Accepted(string tool, SessionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return record.ActiveGoal is { } goal && !GoalMachine.IsPlanned(goal.Phase) && (ChangeTools.Contains(tool, StringComparer.Ordinal) || ExecutionTools.Contains(tool, StringComparer.Ordinal));
    }

    /// <summary>Whether two hidden sets hide the same tools.</summary>
    public static bool Same(IReadOnlySet<string> one, IReadOnlySet<string> other) => one.Count == other.Count && one.All(other.Contains);

    /// <summary>
    /// Why <paramref name="tool"/> is not shown now, in one line for the model, with what to use instead; <paramref name="planned"/> while a
    /// goal is planned, <paramref name="follows"/> while it works an accepted plan.
    /// </summary>
    public static string Why(string tool, bool planned = false, bool follows = false) => tool switch
    {
        KernelTools.TaskState when follows => "task_state is not offered while the goal works an accepted plan: the <plan> section and the todo list keep your place. Go on with the step the <plan> section names.",
        "write" or "edit" or KernelTools.Complete when planned => $"{tool} is offered once the user accepts the plan; nothing changes the workspace while the goal is planned. Draft the plan with submit_plan, then send op submit.",
        KernelTools.Check => "check is offered only while a goal runs. To build or test now, run the command with shell.",
        KernelTools.Complete => "complete is offered only while a goal runs; this session has none. Just answer the user.",
        KernelTools.SubmitPlan => "submit_plan is offered only while a goal is being planned; there is no plan to submit now. Go on with the work.",
        KernelTools.SubmitSummary => "submit_summary is used only when the harness asks for a summary; it has not. Go on with the work.",
        WebDownload => "web_download is offered only while a goal runs, once any plan is accepted. Read a page's text with web_fetch.",
        KernelTools.TaskState or KernelTools.Episode or SourceContext => $"{tool} is offered only while a goal runs. Use todo for a list of steps, and memory for what later sessions should know.",
        _ => $"{tool} is not offered in this session.",
    };
}
