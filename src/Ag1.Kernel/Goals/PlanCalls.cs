using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// A <c>submit_plan</c> call (P4.4 contract 16; plan revision 43, G4; drafts of 2026-12-10).
/// - While the goal is planned, <c>op add</c>, <c>update</c>, <c>cancel</c> and <c>decide</c> change the draft, one
///   <c>submit_plan.draft</c> operation each that asks nobody and records <c>plan.drafted</c>; <c>op list</c> shows the draft.
/// - <c>op submit</c> checks the draft (<see cref="PlanSubmission"/>) and puts it to the owner: <c>goal.plan_submitted</c> follows the
///   proposal; approved, the operation settles with <c>plan.accepted</c>; denied, or with an approval that expired or was voided,
///   <c>plan.rejected</c> follows, and the goal plans again.
/// - Anything else, and any call outside <c>Planning</c>, is one read-only <c>submit_plan.refused</c> operation that asks nobody.
/// </summary>
internal sealed class PlanCalls
{
    /// <summary>What the journal calls a <c>submit_plan</c> that cannot be applied.</summary>
    public const string RefusedKind = "submit_plan.refused";

    /// <summary>What the journal calls a change to a plan's draft, or a look at it.</summary>
    public const string DraftKind = "submit_plan.draft";

    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;

    public PlanCalls(ExecutionScope scope, OperationExecutor executor)
    {
        _scope = scope;
        _executor = executor;
    }

    public async Task RunAsync(ToolCallBlock call, PreparedToolCall prepared, CancellationToken cancellationToken)
    {
        if (ShownTools.Follows(_scope.Record))
        {
            await new PlanRevisions(_scope, _executor).RunAsync(call, prepared, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (_scope.Record.ActiveGoal is not { Phase: GoalPhase.Planning } goal)
        {
            GoalPhase phase = _scope.Record.ActiveGoal?.Phase ?? GoalPhase.None;
            string why = phase == GoalPhase.None
                ? "The session has no goal; a plan is drafted for a goal that is being planned. Do the work directly."
                : $"The goal is {CognitionJson.Word(phase)}, not planning; a plan is drafted and submitted only while the goal is being planned. Go on with the work as the <goal> section says.";
            await RefuseAsync(call, prepared, new ToolException(ErrorCodes.GoalPhaseInvalid, why), cancellationToken).ConfigureAwait(false);
            return;
        }

        string op = call.Arguments.TryGetProperty("op", out JsonElement named) && named.ValueKind == JsonValueKind.String ? named.GetString()! : "list";
        switch (op)
        {
            case "list":
                await DraftAsync(call, prepared, () => new KernelPlan([], View(goal.Plan.Draft)), cancellationToken).ConfigureAwait(false);
                return;
            case "add" or "update" or "cancel" or "decide":
                await EditAsync(call, prepared, goal, op, cancellationToken).ConfigureAwait(false);
                return;
            case "submit":
                await new PlanSubmission(_scope, _executor).RunAsync(call, prepared, goal, cancellationToken).ConfigureAwait(false);
                return;
            default:
                await RefuseAsync(call, prepared, new ToolException(ErrorCodes.ToolArgumentsInvalid, $"Nothing was changed: $/op: '{op}' is not an op; op is add, update, cancel, decide, list or submit."), cancellationToken).ConfigureAwait(false);
                return;
        }
    }

    /// <summary>The draft changed by the call, recorded whole; a call that cannot be applied whole is refused and changes nothing.</summary>
    private async Task EditAsync(ToolCallBlock call, PreparedToolCall prepared, GoalRecord goal, string op, CancellationToken cancellationToken)
    {
        var edits = new PlanEdits(goal.Plan.Draft, accepted: false);
        PlanDocument changed;
        try
        {
            changed = edits.Apply(op, call.Arguments);
        }
        catch (ToolException refused)
        {
            await RefuseAsync(call, prepared, refused, cancellationToken).ConfigureAwait(false);
            return;
        }

        string plan = Encoding.UTF8.GetString(changed.Canonical());
        JsonElement result = CognitionJson.Build(writer =>
        {
            writer.WriteString("op", op);
            writer.WriteStartArray("changed");
            foreach (string id in edits.Changed)
            {
                writer.WriteStringValue(id);
            }

            writer.WriteEndArray();
            writer.WriteNumber("steps", changed.Steps.Count);
            writer.WriteString("next", "the draft is in the <plan> section; go on reading and adding steps, then send op submit with a title");
        });
        await DraftAsync(call, prepared, () => new KernelPlan([new PlanDrafted(goal.Id, plan)], result), cancellationToken).ConfigureAwait(false);
    }

    private Task DraftAsync(ToolCallBlock call, PreparedToolCall prepared, Func<KernelPlan> planned, CancellationToken cancellationToken) =>
        StateOnlyAsync(_executor, DraftKind, call, prepared, planned, cancellationToken);

    /// <summary>A call of <paramref name="kind"/> that changes only the journal, by <paramref name="planned"/>, and asks nobody.</summary>
    public static async Task StateOnlyAsync(OperationExecutor executor, string kind, ToolCallBlock call, PreparedToolCall prepared, Func<KernelPlan> planned, CancellationToken cancellationToken)
    {
        var request = new OperationRequest(
            kind,
            prepared.Entry,
            call.Id,
            prepared.ArgsCanonical,
            ToolEffect.StateOnly,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            prepared.TimeoutMs,
            prepared.RuleArguments,
            Target: null,
            Describe: static () => [])
        {
            Planned = planned,
        };
        await executor.RunAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private Task<OperationRecord> RefuseAsync(ToolCallBlock call, PreparedToolCall prepared, ToolException refusal, CancellationToken cancellationToken) =>
        _executor.RunAsync(Refused(prepared, call.Id, refusal), cancellationToken);

    /// <summary>What the acceptance's result says of the steps' items and how to work them.</summary>
    public const string HowToWork =
        "Each step is an item on the todo list, in the order to work them. Work one step at a time: set its item in_progress, make what it "
        + "produces, run its check with shell, then set the item done. The <plan> section shows the step to work now.";

    /// <summary>
    /// The acceptance of <paramref name="plan"/>, the plan of <paramref name="goal"/> put to the owner (2026-12-10): <c>plan.accepted</c>
    /// after the call's outcome, then a to-do item for each step of a drafted plan, in the order they are worked.
    /// </summary>
    public static KernelPlan Accepting(SessionRecord record, Domain.Ports.IIdSource ids, GoalId goal, PlanId plan, bool byRule = false)
    {
        ArgumentNullException.ThrowIfNull(record);
        PlanDocument? put = record.ActiveGoal is { } active && active.Id == goal ? active.Plan.Submitted : null;
        IReadOnlyList<TodoAdded> seeds = put is { Steps.Count: > 0 } ? PlanProgress.Seeds(put, record.Cognition, ids) : [];
        JsonElement result = CognitionJson.Build(writer =>
        {
            writer.WriteString("plan", TypedId.Format(plan));
            writer.WriteString("accepted", (byRule ? "the plan passed the harness's checks and is accepted by the rule the user chose" : "the user accepted the plan")
                + "; the goal is executing and changes are possible now: write, edit, web_download and complete can be called");
            if (put is { Steps.Count: > 0 } && PlanProgress.WorkOrder(put).FirstOrDefault(static step => step.Cancelled is null) is { } first)
            {
                writer.WriteNumber("items", seeds.Count);
                writer.WriteString("now", PlanProgress.Whole(first));
                writer.WriteString("how", HowToWork);
            }
        });
        return new KernelPlan([], result) { AfterOutcome = [new PlanAccepted(goal, plan, byRule ? true : null), .. seeds] };
    }

    /// <summary>The draft as <c>op list</c> shows it: the whole of it.</summary>
    public static JsonElement View(PlanDocument draft)
    {
        using JsonDocument document = JsonDocument.Parse(draft.Canonical());
        return document.RootElement.Clone();
    }

    /// <summary>A call refused with <paramref name="refusal"/>: read-only, it asks nobody and runs nothing.</summary>
    public static OperationRequest Refused(PreparedToolCall prepared, string callId, ToolException refusal) => new(
        RefusedKind,
        prepared.Entry,
        callId,
        prepared.ArgsCanonical,
        ToolEffect.Read,
        ContainmentTier.ReadOnly,
        MutatesWorkspace: false,
        prepared.Entry.TimeoutMsDefault,
        prepared.RuleArguments,
        Target: null,
        Describe: static () => [])
    {
        Refusal = refusal,
    };
}
