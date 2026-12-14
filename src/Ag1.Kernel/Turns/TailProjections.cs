using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>
/// The tail's projections of the session's task state (design spec §7.12.1 region 3; plan revision 36, K5): the
/// focus and the todo items still to do, as lines, rebuilt for every request from what the journal accepted.
/// </summary>
internal static class TailProjections
{
    /// <summary>One line per focus field that is set, in the contract's order.</summary>
    public static IReadOnlyList<string> Focus(TaskFocusSet focus)
    {
        var lines = new List<string>();
        Add(lines, "objective", focus.Objective);
        Add(lines, "phase", focus.Phase);
        Add(lines, "subgoal", focus.Subgoal);
        Add(lines, "next_action", focus.NextAction);
        Add(lines, "blocker_id", focus.BlockerId is { } blocker ? TypedId.Format(blocker) : null);
        Add(lines, "checkpoint_id", focus.CheckpointId is { } checkpoint ? TypedId.Format(checkpoint) : null);
        return lines;
    }

    /// <summary>
    /// The session's goal while it has not ended (plan revision 43, G6): its id, phase and mode, the objective and the
    /// criteria in one line each, the pinned verifiers, and what its phase means for the next step. None without a goal. A goal whose
    /// text <paramref name="shelf"/> keeps as an artifact shows the beginning of a long objective or criterion and one line on where all
    /// of it is (row D-P8-119). Its spend stands in a section of its own (<see cref="Budget"/>).
    /// </summary>
    public static IReadOnlyList<string> Goal(GoalRecord? goal, ArtifactShelf? shelf = null)
    {
        if (goal is null)
        {
            return [];
        }

        GoalStarted started = goal.Started;
        ArtifactRecorded? whole = Goals.GoalText.Find(shelf, goal.Id);
        var lines = new List<string>
        {
            $"{TypedId.Format(goal.Id)} [{CognitionJson.Word(goal.Phase)}] mode: {(started.Mode == GoalMode.PlanFirst ? "plan first" : "direct")}",
            "objective: " + OneLine(Shown(started.Objective, Goals.GoalText.WholeUnits, whole)),
        };
        lines.AddRange(started.Criteria.Select((criterion, index) => string.Create(CultureInfo.InvariantCulture, $"criterion {index + 1}: {OneLine(Shown(criterion, Goals.GoalText.CriterionUnits, whole))}")));
        lines.AddRange((started.Requirements ?? []).Select(requirement => $"requirement {requirement.Id}: {OneLine(Shown(requirement.Text, Goals.GoalText.CriterionUnits, whole))} - proof: current passed {requirement.VerifierId} receipt (baseline subtraction does not satisfy this)"));
        if (whole is not null)
        {
            lines.Add(Goals.GoalText.ContinuesLine(whole, started));
        }

        lines.Add(started.Verifiers.Count == 0
            ? "verifiers: none - completing this goal will need the user's review"
            : "verifiers: " + string.Join(", ", started.Verifiers.Select(static verifier => verifier.VerifierId)));
        if (Goals.RigorousWords.Line(started) is { } rigorous)
        {
            lines.Add(rigorous);
        }

        if (started.AllowTestChanges)
        {
            lines.Add("tests may be changed for this goal");
        }

        // For each pinned verifier, its latest receipt and whether it is current, and how the goal is finished (audit G8).
        lines.AddRange(Goals.GoalEvidence.Lines(goal).Select(static line => "evidence " + line));
        if (goal.Phase is GoalPhase.Executing or GoalPhase.Verifying)
        {
            lines.Add(started.Verifiers.Count == 0
                ? "to finish: this goal has no verifier. When every criterion is met, call complete once with your summary and evidence: []; do not cite file hashes, operation ids, reads, or other evidence. The user reviews it."
                : (started.Requirements ?? []).Count == 0
                    ? "to finish: check each verifier after your last change (a later change makes its receipt stale), then complete citing a current passed receipt of each"
                    : "to finish: check each verifier after your last change, and prove every non-negotiable requirement with a fresh passing receipt of its named verifier (baseline subtraction never proves one), then complete citing each receipt");
        }

        string? phase = goal.Phase switch
        {
            GoalPhase.Planning => "planning: read and investigate only, then submit_plan; nothing can change the workspace until the user accepts a plan",
            GoalPhase.PlanSubmitted => "the plan waits for the user's answer",
            GoalPhase.Stalled => $"stalled: {Goals.BudgetGate.Explain(goal.StallReason)}; the goal waits for the user to resume it",
            GoalPhase.ReviewRequired => "your completion waits for the user's review: only the user accepts it or returns it to the work",
            GoalPhase.Executing when goal.Returned => "the user reviewed your completion and returned the goal to the work: fix what the review found, verify it with check, and complete it again",
            _ => null,
        };
        if (phase is not null)
        {
            lines.Add(phase);
        }

        return lines;
    }

    /// <summary>
    /// The goal's spend against its limits, and when only verification remains (plan revision 47, B8); none without a goal. A section of
    /// its own (the prompt-cache finding of 2026-12-11): under limits it changes with every request, and a state that keeps its earlier
    /// ones in view then shows these lines again, not the whole goal.
    /// </summary>
    public static IReadOnlyList<string> Budget(GoalRecord? goal, long elapsedMs)
    {
        if (goal is null)
        {
            return [];
        }

        var lines = new List<string> { Goals.BudgetGate.SpendLine(goal, elapsedMs) };
        if (Goals.BudgetLedger.AtWork(goal.Phase) && goal.Ledger.OnlyVerificationRemains(elapsedMs))
        {
            lines.Add("only verification remains of the budget: " + string.Join(", ", Goals.BudgetLedger.VerificationTools.Order(StringComparer.Ordinal)));
        }

        return lines;
    }

    /// <summary>
    /// <paramref name="text"/> as the goal section shows it: whole when it is at most <paramref name="most"/> units or no artifact keeps
    /// the goal's text, otherwise its beginning and an ellipsis.
    /// </summary>
    private static string Shown(string text, int most, ArtifactRecorded? whole) =>
        whole is null || text.Length <= most ? text : Goals.GoalText.Start(text, most) + " …";

    /// <summary>
    /// Every item that is open or in progress, in the list's order: short id, status, text; an item of a plan's step names only its
    /// step (2026-12-10), which the <c>&lt;plan&gt;</c> section shows, so a plan of many steps costs a short line each.
    /// </summary>
    public static IReadOnlyList<string> OpenTodos(CognitionRecord state) =>
        [.. state.Todos
            .Where(static item => item.Status is TodoStatus.Open or TodoStatus.InProgress)
            .Select(static item => $"{TodoNumbers.Short(item)} [{CognitionJson.Word(item.Status)}] {(item.Step is { } step ? "step " + step : OneLine(item.Text))}")];

    /// <summary>
    /// The fewest requests of a turn before an empty list says how it would help: six since row D-P8-102, so a question or a search and
    /// its summary, which take a few, never see it.
    /// </summary>
    public const int PlanAfter = 6;

    /// <summary>
    /// The todo section for request <paramref name="request"/> of a turn (context pass 2B): how far the list has come once anything is
    /// done, then the open items; and, once a turn has run a few requests with no list at all, one line on what a list would give.
    /// The model sees the list paying off — it stays in view when older messages are shortened — rather than being told to keep one.
    /// </summary>
    public static IReadOnlyList<string> Todos(CognitionRecord state, int request)
    {
        IReadOnlyList<string> open = OpenTodos(state);
        int done = state.Todos.Count(static item => item.Status is TodoStatus.Done);
        int kept = state.Todos.Count(static item => item.Status is not TodoStatus.Cancelled);
        if (!state.Todos.Any())
        {
            return request >= PlanAfter ? ["none (optional): for work of several steps a list keeps your place, and it stays in view when older messages are shortened"] : [];
        }

        return done == 0 ? open : [string.Create(System.Globalization.CultureInfo.InvariantCulture, $"done {done} of {kept}"), .. open];
    }

    /// <summary>
    /// Every active task-state entry, in the order they were added (plan revision 54, T1): id, kind, confidence and the
    /// statement, cut after <see cref="StatementUnits"/> units, so that 50 entries cost a bounded tail.
    /// </summary>
    public static IReadOnlyList<string> ActiveEntries(CognitionRecord state) =>
        [.. state.Entries
            .Where(static entry => entry.Status == TaskEntryStatus.Active)
            .Select(static entry => $"{TypedId.Format(entry.Id)} [{CognitionJson.Word(entry.Kind)}{(entry.Confidence is { } confidence ? ", " + CognitionJson.Word(confidence) : string.Empty)}] {OneLine(Cut(entry.Statement))}")];

    /// <summary>
    /// Every active lease, the oldest expiry first (plan revision 54, T1): the artifact, the tool whose result it is,
    /// and when the lease ends, the time the journal computes it to (D6). A time may stand in the tail and only there.
    /// </summary>
    public static IReadOnlyList<string> Leases(ArtifactShelf shelf) =>
        [.. shelf.ActiveLeases
            .OrderBy(static lease => lease.ExpiresUtc)
            .ThenBy(static lease => lease.ArtifactId.ToString(), StringComparer.Ordinal)
            .Select(lease => string.Create(CultureInfo.InvariantCulture, $"{TypedId.Format(lease.ArtifactId)} ({OneLine(shelf.Artifact(lease.ArtifactId)?.Tool ?? "unknown")} result) leased until {lease.ExpiresUtc.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}"))];

    /// <summary>
    /// Every child recovery suspended, oldest first (audit 2026-12-02, G7): its id, profile and the turns a resumed run has left,
    /// how to continue it, and the start of what it had found, which it wrote and so is escaped and cut like a statement.
    /// </summary>
    public static IReadOnlyList<string> SuspendedChildren(SubagentsRecord children) =>
        [.. children.Suspended.Select(static child =>
        {
            string profile = child.Spawned.Profile == SubagentProfile.Implement ? "implement" : "explore";
            string id = TypedId.Format(child.Spawned.SubagentId);
            // Turns left only for a child that has a limit of them (row D-P8-124).
            string left = child.Spawned.Limits.LimitsTurns ? string.Create(CultureInfo.InvariantCulture, $", {Math.Max(1, child.Spawned.Limits.Turns - child.Turns)} turns left") : string.Empty;
            string found = child.Checkpoints.Count == 0 ? "nothing recorded" : OneLine(Cut(child.Checkpoints[^1]));
            return string.Create(CultureInfo.InvariantCulture, $"{id} [{profile}{left}] resume with task profile {profile}, resumeFrom {id}; found so far: {found}");
        })];

    /// <summary>The most UTF-16 units of a statement the tail shows; the whole entry stays readable with <c>task_state get</c>.</summary>
    public const int StatementUnits = 160;

    private static string Cut(string statement) =>
        statement.Length <= StatementUnits ? statement : string.Concat(statement.AsSpan(0, char.IsHighSurrogate(statement[StatementUnits - 1]) ? StatementUnits - 1 : StatementUnits), "…");

    /// <summary>
    /// Text the model or a tool wrote, as one line of the tail: every control character and every other line break (the
    /// line and paragraph separators) becomes a space, so no text can end its line or start one of its own (plan
    /// revision 38); and <c>&amp;</c>, <c>&lt;</c> and <c>&gt;</c> are escaped as entities, so no text can open or close a
    /// section of the tail, a <c>&lt;harness-state&gt;</c> among them (audit of 2026-12-02, SI-06).
    /// </summary>
    public static string OneLine(string text)
    {
        var line = new System.Text.StringBuilder(text.Length);
        foreach (char one in text)
        {
            _ = one switch
            {
                '&' => line.Append("&amp;"),
                '<' => line.Append("&lt;"),
                '>' => line.Append("&gt;"),
                _ when char.IsControl(one) || one is (char)0x2028 or (char)0x2029 => line.Append(' '),
                _ => line.Append(one),
            };
        }

        return line.ToString();
    }

    private static void Add(List<string> lines, string name, string? value)
    {
        if (value is not null)
        {
            lines.Add(name + ": " + OneLine(value));
        }
    }
}
