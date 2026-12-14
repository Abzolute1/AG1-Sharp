using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// Where an accepted plan stands (2026-12-10): its steps in the order they are worked, each step's place from its to-do item, the step
/// to work now and the steps after it. A step is worked after every step it names in <c>after</c>; steps that name none of each other
/// keep the plan's order. A step's to-do item says whether it is done or in progress; a cancelled step is neither open nor done.
/// </summary>
internal sealed class PlanProgress
{
    /// <summary>The longest a step's text is in its to-do item; the whole of it is in the plan.</summary>
    public const int MaxItemText = 140;

    /// <summary>The fewest characters a cut title must keep to be taken for the text it was cut from (<see cref="SameCut"/>).</summary>
    public const int MinCutTitle = 24;

    /// <summary>How many steps after the current one are named.</summary>
    public const int NextShown = 2;

    private readonly Dictionary<string, TodoItem> _items;

    private readonly Func<string, PlanStepChecked?> _checks;

    private readonly Func<string, int> _failures;

    private PlanProgress(PlanDocument plan, int version, Dictionary<string, TodoItem> items, Func<string, PlanStepChecked?> checks, Func<string, int> failures)
    {
        (_checks, _failures) = (checks, failures);
        (Plan, Version) = (plan, version);
        _items = items;
        Order = WorkOrder(plan);
        PlanStep[] open = [.. Order.Where(step => step.Cancelled is null && !IsDone(step.Id))];
        Current = open.FirstOrDefault(step => Status(step.Id) == TodoStatus.InProgress)
            ?? open.FirstOrDefault(step => step.After.All(after => IsDone(after) || plan.Step(after) is null or { Cancelled: not null }))
            ?? open.FirstOrDefault();
        Next = [.. open.Where(step => !ReferenceEquals(step, Current)).Take(NextShown)];
        Done = Order.Count(step => step.Cancelled is null && IsDone(step.Id));
        Cancelled = plan.Steps.Count(static step => step.Cancelled is not null);
    }

    /// <summary>The accepted plan.</summary>
    public PlanDocument Plan { get; }

    /// <summary>Its version: 1 as accepted, one more for each revision.</summary>
    public int Version { get; }

    /// <summary>Every step, cancelled ones too, in the order they are worked.</summary>
    public IReadOnlyList<PlanStep> Order { get; }

    /// <summary>The step to work now: the one in progress, else the first open step whose steps before it are done; null when none is open.</summary>
    public PlanStep? Current { get; }

    /// <summary>The open steps after <see cref="Current"/>, at most <see cref="NextShown"/>.</summary>
    public IReadOnlyList<PlanStep> Next { get; }

    /// <summary>How many standing steps are done.</summary>
    public int Done { get; }

    /// <summary>How many steps were cancelled.</summary>
    public int Cancelled { get; }

    /// <summary>How many steps stand.</summary>
    public int Standing => Plan.Steps.Count - Cancelled;

    /// <summary>Where the accepted plan of <paramref name="goal"/> stands by <paramref name="state"/>'s to-do list; null when it has none.</summary>
    public static PlanProgress? Of(GoalRecord goal, CognitionRecord state)
    {
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(state);
        if (goal.Plan.Accepted is not { } plan)
        {
            return null;
        }

        // The latest item of each step that is not cancelled: an item cancelled by mistake leaves the step open.
        var items = new Dictionary<string, TodoItem>(StringComparer.Ordinal);
        foreach (TodoItem item in state.Todos.Where(static item => item.Step is not null && item.Status != TodoStatus.Cancelled))
        {
            items[item.Step!] = item;
        }

        return new PlanProgress(plan, goal.Plan.Version, items, goal.Plan.LastCheck, goal.Plan.FailuresSincePass);
    }

    /// <summary>The status of <paramref name="step"/>'s to-do item; <c>Open</c> when it has none.</summary>
    public TodoStatus Status(string step) => Item(step)?.Status ?? TodoStatus.Open;

    /// <summary>The to-do item of <paramref name="step"/>; null when it has none.</summary>
    public TodoItem? Item(string step) => _items.GetValueOrDefault(step);

    /// <summary>The step now as the tail and the continuation show it: whole, with its to-do item.</summary>
    public string Now(PlanStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        string line = Item(step.Id) is { } item ? Whole(step) + " | item " + TodoNumbers.Short(item) : Whole(step);
        return _checks(step.Id) is { } last ? line + (last.Passed ? " | check passed" : " | check failed") : line;
    }

    /// <summary>How many runs of <paramref name="step"/>'s check have failed since it last passed.</summary>
    public int Failures(string step) => _failures(step);

    /// <summary>
    /// The group finished just before <see cref="Current"/> begins its own (2026-12-10): when the step now is the first of its group to be
    /// worked, and every standing step of the group worked before it is done, that group and its steps; null otherwise.
    /// </summary>
    public (string Group, IReadOnlyList<string> Steps)? Finished()
    {
        if (Current is not { Group: { } group } now || Order.Any(step => step.Cancelled is null && string.Equals(step.Group, group, StringComparison.Ordinal) && Status(step.Id) is not TodoStatus.Open))
        {
            return null;
        }

        PlanStep? before = Order.TakeWhile(step => !ReferenceEquals(step, now)).LastOrDefault(step => step.Cancelled is null && step.Group is not null && !string.Equals(step.Group, group, StringComparison.Ordinal));
        if (before is not { Group: { } finished })
        {
            return null;
        }

        PlanStep[] steps = [.. Order.Where(step => step.Cancelled is null && string.Equals(step.Group, finished, StringComparison.Ordinal))];
        return steps.All(step => IsDone(step.Id)) ? (finished, [.. steps.Select(static step => step.Id)]) : null;
    }

    /// <summary>Whether <paramref name="step"/>'s to-do item is done.</summary>
    public bool IsDone(string step) => Status(step) == TodoStatus.Done;

    /// <summary>The steps of <paramref name="plan"/> in the order they are worked: each after the steps it names, else in the plan's order.</summary>
    public static IReadOnlyList<PlanStep> WorkOrder(PlanDocument plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var order = new List<PlanStep>(plan.Steps.Count);
        var known = plan.Steps.Select(static step => step.Id).ToHashSet(StringComparer.Ordinal);
        while (order.Count < plan.Steps.Count)
        {
            // The first step whose named steps are placed; a circle, which the validator refuses, is broken in the plan's order.
            PlanStep next = plan.Steps.FirstOrDefault(step => !placed.Contains(step.Id) && step.After.All(after => placed.Contains(after) || !known.Contains(after)))
                ?? plan.Steps.First(step => !placed.Contains(step.Id));
            placed.Add(next.Id);
            order.Add(next);
        }

        return order;
    }

    /// <summary>
    /// The to-do items an accepted <paramref name="plan"/> starts: one per standing step, in the order they are worked, after the items
    /// <paramref name="state"/> holds. Each names its step, and its text is the step's id and the start of its text.
    /// </summary>
    public static IReadOnlyList<TodoAdded> Seeds(PlanDocument plan, CognitionRecord state, IIdSource ids)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(state);
        int position = state.NextPosition;
        return [.. WorkOrder(plan).Where(static step => step.Cancelled is null)
            .Select((step, index) => new TodoAdded(TodoItemId.New(ids), ItemText(step), position + index, step.Id))];
    }

    /// <summary>A step's to-do text: its id and the start of its text, on one line.</summary>
    public static string ItemText(PlanStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        string text = step.Text.ReplaceLineEndings(" ");
        return step.Id + ": " + (text.Length <= MaxItemText ? text : text[..MaxItemText] + "…");
    }

    /// <summary>
    /// Whether <paramref name="title"/> and an item's <paramref name="text"/> are the same text cut at different lengths (2026-12-12): a step's
    /// to-do title is its start, cut with an ellipsis, and a model copies the step from wherever it read it, whole or cut. They agree when one
    /// of them was cut and the shorter, without its ellipsis, is the start of the longer and at least <see cref="MinCutTitle"/> characters.
    /// </summary>
    public static bool SameCut(string text, string title)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(title);
        if (!text.EndsWith('…') && !title.EndsWith('…'))
        {
            return false;
        }

        string held = text.TrimEnd('…');
        string sent = title.TrimEnd('…');
        (string shorter, string longer) = held.Length <= sent.Length ? (held, sent) : (sent, held);
        return shorter.Length >= MinCutTitle && longer.StartsWith(shorter, StringComparison.Ordinal);
    }

    /// <summary>The step whole on one line: id, group, text, what it makes and exports, its check, the lines it cites.</summary>
    public static string Whole(PlanStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var line = new System.Text.StringBuilder(step.Id);
        if (step.Group is { } group)
        {
            line.Append(" [").Append(group).Append(']');
        }

        line.Append(' ').Append(step.Text.ReplaceLineEndings(" "));
        Part(line, "makes", step.Produces);
        Part(line, "exports", step.Exports);
        if (step.Check is { } check)
        {
            line.Append(" | check: ").Append(check.ReplaceLineEndings(" "));
            if (step.Expect is { } expect)
            {
                line.Append(" (output contains \"").Append(expect).Append("\")");
            }
        }

        if (step.Verifier is { } verifier)
        {
            line.Append(" | verifier: ").Append(verifier);
        }

        Part(line, "spec", step.Spec);
        return line.ToString();
    }

    /// <summary>Why a goal whose plan has open steps does not complete: the steps, and what finishes or cancels one.</summary>
    public static string Unfinished(PlanProgress plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        string[] open = [.. plan.Order.Where(step => step.Cancelled is null && !plan.IsDone(step.Id)).Select(static step => step.Id)];
        string named = string.Join(", ", open.Take(12)) + (open.Length > 12 ? string.Create(CultureInfo.InvariantCulture, $" and {open.Length - 12} more") : string.Empty);
        return $"The plan has steps that are not done: {named}. Nothing was committed: the goal completes once every step of its plan is done. "
            + "Finish each (its item is done once its check passes), or cancel one with submit_plan op cancel, its id and a reason, which the user sees.";
    }

    /// <summary>How far the plan has come, in words: done of standing, and how many were cancelled.</summary>
    public string Count() => string.Create(CultureInfo.InvariantCulture, $"{Done} of {Standing} steps done{(Cancelled > 0 ? $", {Cancelled} cancelled" : string.Empty)}");

    private static void Part(System.Text.StringBuilder line, string name, IReadOnlyList<string> values)
    {
        if (values.Count > 0)
        {
            line.Append(" | ").Append(name).Append(' ').Append(string.Join(", ", values));
        }
    }
}
