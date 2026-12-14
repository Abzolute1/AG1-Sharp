using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// <c>submit_plan</c> with <c>op submit</c> (2026-12-10): the draft is checked against the goal's journal (<see cref="PlanValidator"/>),
/// and a draft with problems is refused with all of them in one message; a draft without is put to the owner, the approval bound to the
/// whole plan through the action digest. The plan's title is the call's or the draft's.
/// </summary>
internal sealed class PlanSubmission
{
    /// <summary>What the journal calls the digest run over the files a goal names.</summary>
    public const string NamedKind = "submit_plan.named";

    /// <summary>How a rejection's reason begins when it is what the owner said (2026-12-10).</summary>
    public const string OwnerSaid = "the user said: ";

    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;

    public PlanSubmission(ExecutionScope scope, OperationExecutor executor)
    {
        _scope = scope;
        _executor = executor;
    }

    public async Task RunAsync(ToolCallBlock call, PreparedToolCall prepared, GoalRecord goal, CancellationToken cancellationToken)
    {
        string? title = call.Arguments.TryGetProperty("title", out JsonElement given) && given.ValueKind == JsonValueKind.String ? given.GetString()!.Trim() : goal.Plan.Draft.Title;
        PlanDocument plan = goal.Plan.Draft with { Title = title };
        var problems = new List<string>();
        if (title is not { Length: > 0 and <= 200 })
        {
            problems.Add("$/title: op submit needs title, 1 to 200 characters, naming the plan");
        }

        PlanFacts facts = await FactsAsync(call.Id, goal, cancellationToken).ConfigureAwait(false);
        problems.AddRange(PlanValidator.Problems(plan, facts));
        if (problems.Count > 0)
        {
            await _executor.RunAsync(PlanCalls.Refused(prepared, call.Id, new ToolException(ErrorCodes.ToolArgumentsInvalid, Refusal(problems))), cancellationToken).ConfigureAwait(false);
            return;
        }

        byte[] canonical = plan.Canonical();
        PlanId id = PlanId.New(_scope.Ports.Ids);
        BlobReference stored = await ReceiptStore.StoreAsync(_scope.Ports.Blobs, canonical).ConfigureAwait(false);
        bool retitled = !string.Equals(title, goal.Plan.Draft.Title, StringComparison.Ordinal);
        var request = new OperationRequest(
            prepared.Entry.Name,
            prepared.Entry,
            call.Id,
            prepared.ArgsCanonical,
            prepared.Entry.Effect,
            _scope.TierFor(prepared.Entry.Effect, prepared.Entry.MinTier),
            prepared.Entry.MutatesWorkspace,
            prepared.TimeoutMs,
            prepared.RuleArguments,
            Target: null,
            () => Fields(plan),
            CommandDigest: stored.Digest)
        {
            // Submitted once proposed, before the owner is asked: the journal takes it only while the operation waits (D1). The approval's
            // action digest binds the whole plan through its digest.
            AfterProposed = async operation => await _scope.Journal.AppendAsync(
                [.. retitled ? [new PlanDrafted(goal.Id, Encoding.UTF8.GetString(canonical))] : Array.Empty<EventPayload>(), new GoalPlanSubmitted(goal.Id, id, operation.Id, stored.Digest)]).ConfigureAwait(false),
            Plan = (goal.Id, id),
            PlanByRule = goal.Started.PlanByRule == true,
        };
        OperationRecord settled = await _executor.RunAsync(request, cancellationToken).ConfigureAwait(false);
        string? rejected = settled.State switch
        {
            OperationState.Denied when string.Equals(settled.Reason, Reasons.UserDenied, StringComparison.Ordinal) =>
                _scope.OwnerSaid.TryGetValue(settled.Id, out string? said) ? OwnerSaid + said : string.Empty,
            OperationState.Denied => "the plan could not be put to the user: " + settled.Reason,
            OperationState.Expired => "the approval expired",
            OperationState.Voided => "the approval could no longer be used",
            _ => null,
        };
        if (rejected is not null && _scope.Record.ActiveGoal is { Phase: GoalPhase.PlanSubmitted } waiting && waiting.SubmittedPlan == id)
        {
            // The goal plans again (R5b); the user's own denial is recorded without a reason of the harness's.
            await _scope.Journal.AppendAsync(new PlanRejected(goal.Id, id, rejected.Length == 0 ? null : rejected)).ConfigureAwait(false);
        }
    }

    /// <summary>The refusal of a draft with <paramref name="problems"/>: every one of them, numbered, in one message.</summary>
    public static string Refusal(IReadOnlyList<string> problems) =>
        "The plan was not submitted; nothing was put to the user. Fix these with op add or op update, then send op submit again: "
        + string.Join("; ", problems.Select(static (problem, index) => string.Create(CultureInfo.InvariantCulture, $"{index + 1}) {problem}"))) + ".";

    /// <summary>What the draft is checked against: the specification as read in the goal, the goal's named files that do not exist, its verifiers, the to-do list's room.</summary>
    internal async Task<PlanFacts> FactsAsync(string callId, GoalRecord goal, CancellationToken cancellationToken)
    {
        var coverage = new ReadCoverage();
        var specs = new List<SpecReading>();
        foreach (GoalSpecFile spec in goal.Started.Specs ?? [])
        {
            (IReadOnlyList<(int First, int Last)> merged, _) = await coverage.ReadAsync(_scope.Record, _scope.Ports.Blobs, spec.Path, spec.Sha256, cancellationToken).ConfigureAwait(false);
            IReadOnlyDictionary<int, string> text = await coverage.LinesAsync(_scope.Record, _scope.Ports.Blobs, spec.Path, spec.Sha256, cancellationToken).ConfigureAwait(false);
            specs.Add(new SpecReading(spec.Path, spec.Lines, ReadCoverage.Missing(merged, 1, spec.Lines), text));
        }

        string said = string.Join("\n", [goal.Started.Objective, .. goal.Started.Criteria]);
        string[] named = [.. PlanValidator.NamedPaths(said)
            .Where(path => !specs.Any(spec => string.Equals(spec.Path, path, StringComparison.OrdinalIgnoreCase)))
            .Take(KernelTools.MaxDigestPaths)];
        IReadOnlyDictionary<string, string?>? found = named.Length == 0 ? null
            : await FileDigests.RunAsync(_scope, _executor, NamedKind, callId + ":named", named, cancellationToken).ConfigureAwait(false);

        // A file is to be produced when the digest run found none; when the run failed, nothing is asked of the plan for the named files.
        string[] missing = found is null ? [] : [.. named.Where(path => found.TryGetValue(path, out string? sha) && sha is null)];
        int open = _scope.Record.Cognition.Todos.Count(static item => item.Status is TodoStatus.Open or TodoStatus.InProgress);
        // A strength check or the review judges the whole goal once its steps are done (the rigorous goal), so no step names one.
        string[] verifiers = [.. goal.Started.Verifiers.Where(static verifier => !RigorousEscalation.IsRigorous(verifier.Kind)).Select(static verifier => verifier.VerifierId)];
        return new PlanFacts(specs, missing, verifiers, TodoCalls.MaxOpen - open)
        {
            Whole = [.. goal.Started.Verifiers.Where(static verifier => RigorousEscalation.IsRigorous(verifier.Kind)).Select(static verifier => verifier.VerifierId)],
            UseOnly = [.. missing.Where(path => PlanValidator.UseOnly(said, path))],
        };
    }

    /// <summary>The plan as the owner is asked about it: its title, each step with what it produces and how it is checked, each decision.</summary>
    public static IReadOnlyList<ApprovalField> Fields(PlanDocument plan)
    {
        var fields = new List<ApprovalField> { new("Plan", plan.Title ?? string.Empty) };
        foreach (PlanStep step in plan.Standing)
        {
            var text = new StringBuilder(step.Text);
            Line(text, "produces", step.Produces);
            Line(text, "exports", step.Exports);
            if (step.Check is { } check)
            {
                text.Append("\ncheck: ").Append(check);
                if (step.Expect is { } expect)
                {
                    text.Append(" (output contains \"").Append(expect).Append("\")");
                }
            }

            if (step.Verifier is { } verifier)
            {
                text.Append("\nverifier: ").Append(verifier);
            }

            Line(text, "after", step.After);
            Line(text, "spec", step.Spec);
            fields.Add(new ApprovalField(step.Group is { } group ? $"Step {step.Id} ({group})" : $"Step {step.Id}", text.ToString()));
        }

        fields.AddRange(plan.Decisions.Select(static decision => new ApprovalField($"Decision {decision.Id}", decision.Text)));
        return fields;
    }

    private static void Line(StringBuilder text, string name, IReadOnlyList<string> values)
    {
        if (values.Count > 0)
        {
            text.Append('\n').Append(name).Append(": ").Append(string.Join(", ", values));
        }
    }
}
