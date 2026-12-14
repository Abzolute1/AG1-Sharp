using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// A <c>submit_plan</c> call while the goal works its accepted plan (2026-12-10): <c>op list</c> shows the plan as it stands; <c>op add</c>,
/// <c>op update</c>, <c>op cancel</c> and <c>op decide</c>, each with a reason, revise it as a new version (<c>plan.revised</c>, with the
/// reason), and the to-do list with it in the same batch: a step added gets its item, a step updated its item's text, a step cancelled its
/// item cancelled. A done step stays done. The revised plan is checked as a submitted one is, and a step whose check, files or exports
/// change is checked anew. Each is one <c>submit_plan.revise</c> operation that asks nobody; the owner sees every revision and why. A
/// call that cannot be applied whole changes nothing and says what is wrong.
/// </summary>
internal sealed class PlanRevisions
{
    /// <summary>What the journal calls a change to an accepted plan, or a look at it.</summary>
    public const string Kind = "submit_plan.revise";

    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;

    public PlanRevisions(ExecutionScope scope, OperationExecutor executor) => (_scope, _executor) = (scope, executor);

    public async Task RunAsync(ToolCallBlock call, PreparedToolCall prepared, CancellationToken cancellationToken)
    {
        GoalRecord goal = _scope.Record.ActiveGoal!;
        PlanDocument plan = goal.Plan.Accepted!;
        string op = call.Arguments.TryGetProperty("op", out JsonElement named) && named.ValueKind == JsonValueKind.String ? named.GetString()! : "list";
        if (op is "list")
        {
            await PlanCalls.StateOnlyAsync(_executor, Kind, call, prepared, () => new KernelPlan([], PlanCalls.View(plan)), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (op is not ("add" or "update" or "cancel" or "decide"))
        {
            await Refuse(call, prepared, $"Nothing was changed: $/op: the plan is accepted; op {op} does not apply to it now. op add, update, cancel or decide, each with a reason, revises it; op list shows it.", cancellationToken).ConfigureAwait(false);
            return;
        }

        var edits = new PlanEdits(plan, accepted: true);
        PlanDocument changed;
        try
        {
            changed = edits.Apply(op, call.Arguments);
        }
        catch (ToolException refused)
        {
            await _executor.RunAsync(PlanCalls.Refused(prepared, call.Id, refused), cancellationToken).ConfigureAwait(false);
            return;
        }

        string reason = call.Arguments.GetProperty("reason").GetString()!;
        PlanProgress progress = PlanProgress.Of(goal, _scope.Record.Cognition)!;
        if (op is "update" or "cancel" && edits.Changed.Where(progress.IsDone).ToArray() is { Length: > 0 } done)
        {
            await Refuse(call, prepared, $"Nothing was changed: {string.Join(", ", done)} {(done.Length == 1 ? "is" : "are")} done, and a done step stays done. Change only steps that are not; op add adds one.", cancellationToken).ConfigureAwait(false);
            return;
        }

        if (op is "add" or "update" && await ProblemsAsync(call.Id, goal, plan, changed, edits.Changed, cancellationToken).ConfigureAwait(false) is { Count: > 0 } problems)
        {
            await Refuse(call, prepared, "Nothing was changed: the plan as revised would have these problems: "
                + string.Join("; ", problems.Select(static (problem, index) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{index + 1}) {problem}")))
                + ". Fix them in the call and send it again.", cancellationToken).ConfigureAwait(false);
            return;
        }

        EventPayload[] items = Items(op, edits.Changed, changed, progress);
        var revised = new PlanRevised(goal.Id, goal.Plan.AcceptedId!.Value, goal.Plan.Version + 1, Encoding.UTF8.GetString(changed.Canonical()), reason);
        JsonElement result = CognitionJson.Build(writer =>
        {
            writer.WriteString("op", op);
            writer.WriteStartArray(op is "cancel" ? "cancelled" : "changed");
            foreach (string id in edits.Changed)
            {
                writer.WriteStringValue(id);
            }

            writer.WriteEndArray();
            writer.WriteNumber("version", revised.Version);
            writer.WriteString("next", "the user sees the revision and its reason; go on with the step the <plan> section names");
        });
        await PlanCalls.StateOnlyAsync(_executor, Kind, call, prepared, () => new KernelPlan([revised, .. items], result), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The to-do list's part of the revision: an item for each step added, new text for each step updated, cancelled items for each step cancelled.</summary>
    private EventPayload[] Items(string op, IReadOnlyList<string> changed, PlanDocument plan, PlanProgress progress)
    {
        int position = _scope.Record.Cognition.NextPosition;
        return op switch
        {
            "add" => [.. changed.Select(plan.Step).OfType<PlanStep>().Select((step, index) => new TodoAdded(TodoItemId.New(_scope.Ports.Ids), PlanProgress.ItemText(step), position + index, step.Id))],
            "update" => [.. changed.Select(plan.Step).OfType<PlanStep>()
                .Select(step => (Step: step, Item: progress.Item(step.Id)))
                .Where(static pair => pair.Item is { Status: TodoStatus.Open or TodoStatus.InProgress } item && !string.Equals(item.Text, PlanProgress.ItemText(pair.Step), StringComparison.Ordinal))
                .Select(static pair => new TodoUpdated(pair.Item!.Id, Text: PlanProgress.ItemText(pair.Step)))],
            "cancel" => [.. changed.Select(progress.Item).OfType<TodoItem>()
                .Where(static item => item.Status is TodoStatus.Open or TodoStatus.InProgress)
                .Select(static item => new TodoUpdated(item.Id, Status: TodoStatus.Cancelled))],
            _ => [],
        };
    }

    /// <summary>
    /// What a revision that adds or changes steps leaves wrong, as a submitted plan is checked: every problem the validator finds, but
    /// the to-do list's room is asked only of the steps added, since the others have their items already.
    /// </summary>
    private async Task<IReadOnlyList<string>> ProblemsAsync(string callId, GoalRecord goal, PlanDocument before, PlanDocument after, IReadOnlyList<string> changed, CancellationToken cancellationToken)
    {
        PlanFacts facts = await new PlanSubmission(_scope, _executor).FactsAsync(callId, goal, cancellationToken).ConfigureAwait(false);
        int added = changed.Count(id => before.Step(id) is null);
        var problems = new List<string>(PlanValidator.Problems(after, facts with { TodoRoom = int.MaxValue }));
        if (added > facts.TodoRoom)
        {
            problems.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"it adds {added} steps and the to-do list has room for {facts.TodoRoom} more open items"));
        }

        return problems;
    }

    private Task<OperationRecord> Refuse(ToolCallBlock call, PreparedToolCall prepared, string why, CancellationToken cancellationToken) =>
        _executor.RunAsync(PlanCalls.Refused(prepared, call.Id, new ToolException(ErrorCodes.ToolArgumentsInvalid, why)), cancellationToken);
}
