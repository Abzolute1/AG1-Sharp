using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The gate on an accepted plan's steps (2026-12-10). A step's to-do item is done only when the step's own check passed when it last ran
/// (<see cref="StepChecks"/>), every file it produces exists and is as it was then, and its code files export the names it gives; or,
/// for a step a pinned verifier checks, when that verifier has a current pass. A step's item is not cancelled with <c>todo</c>: a step is
/// cancelled with <c>submit_plan op cancel</c> and a reason, which the owner sees. A <c>todo</c> call that would do either changes nothing
/// and says, step by step, what is missing.
/// </summary>
internal sealed class StepGate
{
    /// <summary>What the journal calls the digests of the products of the steps a todo call marks done.</summary>
    public const string DigestKind = "plan.done";

    /// <summary>What the journal calls a read of a code file whose exports are checked.</summary>
    public const string ExportsKind = "plan.exports";

    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;

    public StepGate(ExecutionScope scope, OperationExecutor executor) => (_scope, _executor) = (scope, executor);

    /// <summary>
    /// What a <c>todo</c> call with <paramref name="arguments"/> that marks plan steps done is judged by: the products' digests and the
    /// names unexported, read now. Null when the goal works no accepted plan or the call marks no step done.
    /// </summary>
    public async Task<StepFacts?> PrepareAsync(string callId, JsonElement arguments, CancellationToken cancellationToken)
    {
        if (!ShownTools.Follows(_scope.Record) || _scope.Record.ActiveGoal is not { } goal || goal.Plan.Accepted is not { } plan)
        {
            return null;
        }

        KernelPlan tried;
        try
        {
            // The call as it would be applied, against a copy of the list; its ids are thrown away.
            tried = new TodoCalls(_scope.Record.Cognition, new Spare()).Plan(arguments);
        }
        catch (ToolException)
        {
            return null;
        }

        PlanStep[] done = [.. Marked(_scope.Record.Cognition, tried.Events).Where(static mark => mark.Status == TodoStatus.Done)
            .Select(mark => plan.Step(mark.Step)).OfType<PlanStep>().Where(static step => step.Check is not null)];
        if (done.Length == 0)
        {
            return null;
        }

        IReadOnlyDictionary<string, string?>? digests = await FileDigests.RunAsync(_scope, _executor, DigestKind, callId + ":done", done.SelectMany(static step => step.Produces), cancellationToken).ConfigureAwait(false);
        var unexported = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        int read = 0;
        foreach (PlanStep step in done.Where(static step => step.Exports.Count > 0 && step.Produces.Any(ExportScan.Reads)))
        {
            var texts = new List<string>();
            foreach (string path in step.Produces.Where(ExportScan.Reads))
            {
                texts.Add(await ReadAsync(callId + ":exports:" + (++read).ToString(CultureInfo.InvariantCulture), path, cancellationToken).ConfigureAwait(false) ?? string.Empty);
            }

            string[] missing = [.. step.Exports.Where(name => !texts.Any(text => ExportScan.Exports(text, name)))];
            if (missing.Length > 0)
            {
                unexported[step.Id] = missing;
            }
        }

        return new StepFacts(digests, unexported);
    }

    /// <summary>
    /// Refuses <paramref name="events"/>, a <c>todo</c> call's, when they mark a step done that is not, or cancel a step's item; the
    /// refusal names every step and what it lacks. <paramref name="facts"/> are what <see cref="PrepareAsync"/> found.
    /// </summary>
    /// <exception cref="ToolException">A step cannot be marked so.</exception>
    public static void Require(SessionRecord record, IReadOnlyList<EventPayload> events, StepFacts? facts)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(events);
        if (!ShownTools.Follows(record) || record.ActiveGoal is not { } goal || goal.Plan.Accepted is not { } plan)
        {
            return;
        }

        var problems = new List<string>();
        foreach ((string id, TodoStatus status) in Marked(record.Cognition, events))
        {
            if (plan.Step(id) is not { Cancelled: null } step)
            {
                continue;
            }

            if (status == TodoStatus.Cancelled)
            {
                problems.Add($"{id} is a step of the accepted plan: cancel it with submit_plan op cancel, id {id} and a reason, which the user sees");
            }
            else
            {
                problems.AddRange(Lacks(goal, step, facts));
            }
        }

        if (problems.Count > 0)
        {
            throw new ToolException(ErrorCodes.GoalCommitRejected, "Nothing was changed: " + string.Join("; ", problems.Select(static (problem, index) => string.Create(CultureInfo.InvariantCulture, $"{index + 1}) {problem}"))) + ".");
        }
    }

    /// <summary>What <paramref name="step"/> lacks to be done; nothing when it is.</summary>
    private static IEnumerable<string> Lacks(GoalRecord goal, PlanStep step, StepFacts? facts)
    {
        if (step.Verifier is { } verifier && step.Check is null)
        {
            if (goal.LatestReceipt(verifier) is not { Status: VerificationStatus.Passed } receipt || goal.ChangedSince(receipt))
            {
                yield return $"{step.Id} is checked by the verifier {verifier}, which has no pass since the last change: run check {verifier}, then mark it done";
            }

            yield break;
        }

        string check = step.Check ?? string.Empty;
        if (goal.Plan.LastCheck(step.Id) is not { } last)
        {
            // A check counts only as the whole command (StepChecks.Same), which the refusal says (2026-12-11): a model ran it inside a longer
            // command, after the commands that wrote the step's files, and was told only that it had not run.
            yield return $"{step.Id}'s check has not run: run `{check}` {StepChecks.WholeCommand}; the step is done once it passes; {StepChecks.CheckToolDoesNotCount}";
            yield break;
        }

        if (!last.Passed)
        {
            yield return $"{step.Id}'s check failed when it last ran{(step.Expect is { } expect ? $" (it passes on exit 0 with \"{expect}\" in its output)" : string.Empty)}: fix what it found and run `{check}` again";
            yield break;
        }

        if (facts?.Digests is not { } now)
        {
            yield return $"{step.Id}'s files could not be read to see that they are as its check found them: mark it done again";
            yield break;
        }

        var changed = new List<string>();
        foreach (StepProduct product in last.Products)
        {
            string? current = StepChecks.Digest(now, product.Path);
            if (current is null)
            {
                yield return $"{step.Id} produces {product.Path}, which does not exist";
            }
            else if (!string.Equals(current, product.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                changed.Add(product.Path);
            }
        }

        if (changed.Count > 0)
        {
            // How the check must run, as when it has not run (2026-12-11): a model told only "run it again" ran it piped into another
            // command, then through the check tool, neither of which counts for a step, and the goal stalled on the repeated refusal.
            yield return $"{string.Join(", ", changed)} changed after {step.Id}'s check passed: run `{check}` again {StepChecks.WholeCommand}; {StepChecks.CheckToolDoesNotCount}";
        }

        if (facts.Unexported.TryGetValue(step.Id, out IReadOnlyList<string>? missing))
        {
            yield return $"{step.Id}'s files do not export {string.Join(", ", missing)}, which the step names: export {(missing.Count == 1 ? "it" : "them")} as the specification says";
        }
    }

    /// <summary>Each plan step whose item <paramref name="events"/> set done or cancelled, with the status set.</summary>
    private static IEnumerable<(string Step, TodoStatus Status)> Marked(CognitionRecord state, IReadOnlyList<EventPayload> events)
    {
        var steps = state.Todos.Where(static item => item.Step is not null).ToDictionary(static item => item.Id, static item => item.Step!);
        return events.OfType<TodoUpdated>()
            .Where(updated => updated.Status is TodoStatus.Done or TodoStatus.Cancelled && steps.ContainsKey(updated.ItemId))
            .Select(updated => (steps[updated.ItemId], updated.Status!.Value));
    }

    /// <summary>The text of <paramref name="path"/>, read contained and read-only; null when it cannot be read.</summary>
    private async Task<string?> ReadAsync(string callId, string path, CancellationToken cancellationToken)
    {
        using JsonDocument arguments = JsonDocument.Parse(CognitionJson.Build(writer => writer.WriteString("path", path)).GetRawText());
        if (!_scope.Ports.Catalog.TryPrepare("read", arguments.RootElement, out PreparedToolCall? prepared, out _))
        {
            return null;
        }

        var request = new OperationRequest(
            ExportsKind,
            prepared.Entry,
            callId,
            prepared.ArgsCanonical,
            ToolEffect.Read,
            Domain.Containment.ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            prepared.TimeoutMs,
            prepared.RuleArguments,
            Target: null,
            Describe: static () => []);
        OperationRecord read = await _executor.RunAsync(request, cancellationToken).ConfigureAwait(false);
        if (read is not { State: OperationState.Succeeded, ResultDigest: { } digest })
        {
            return null;
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(_scope.Ports.Blobs, digest, cancellationToken).ConfigureAwait(false);
        return receipt.Data.ValueKind == JsonValueKind.Object && receipt.Data.TryGetProperty("text", out JsonElement text) ? text.GetString() : null;
    }

    /// <summary>Ids for a call that is only tried: never recorded.</summary>
    private sealed class Spare : IIdSource
    {
        private ulong _next;

        public UInt128 Next() => new(ulong.MaxValue, ++_next);
    }
}
