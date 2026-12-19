using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// Runs a Kernel tool once its start is journaled (plan revision 36, design notes K1, K2,
/// K4): the call becomes journal events, which settle in one batch with <c>op.succeeded</c>. The journal is the
/// validator: a batch it refuses stores nothing, and the operation is settled <c>op.failed</c> with the journal's code.
/// </summary>
internal sealed class KernelToolRun
{
    private readonly ExecutionScope _scope;

    public KernelToolRun(ExecutionScope scope) => _scope = scope;

    private CognitionRecord State => _scope.Record.Cognition;

    public async Task SettleAsync(OperationRecord operation, OperationRequest request, CancellationToken cancellationToken = default)
    {
        using JsonDocument document = JsonDocument.Parse(request.ArgsCanonical);
        KernelPlan planned;
        try
        {
            planned = request.Skill is { } skill ? Skills.SkillReads.Plan(_scope, operation, skill) : request.Planned is { } own ? own() : request.Entry.Name switch
            {
                KernelTools.TaskState => PlanTaskState(document.RootElement, request.VerifiedFiles),
                KernelTools.Todo => PlanTodo(document.RootElement, request.Steps),
                KernelTools.Memory => await new Memory.MemoryCalls(_scope, operation).PlanAsync(document.RootElement, request.VerifiedFiles).ConfigureAwait(false),
                KernelTools.Episode => await new Episodes.EpisodeCalls(_scope).PlanAsync(document.RootElement, request.VerifiedFiles).ConfigureAwait(false),
                // The user approved the plan's submission: that is its acceptance, after the outcome in its batch (G4), with its steps' items.
                KernelTools.SubmitPlan => request.Plan is { } submitted
                    ? Goals.PlanCalls.Accepting(_scope.Record, _scope.Ports.Ids, submitted.Goal, submitted.Plan, byRule: operation.Basis == AuthorizationBasis.Policy)
                    : throw new ToolException(ErrorCodes.GoalPhaseInvalid, "No plan was submitted with this call."),
                KernelTools.Complete => await new Goals.CompleteCalls(_scope).PlanAsync(operation, document.RootElement).ConfigureAwait(false),

                // A review runs its reviewer within the check's operation, as a task runs its child (2026-12-10); the reviewer's verdict
                // is answered within its own.
                KernelTools.Check when request.Review => await new Review.ReviewRun(_scope, operation).PlanAsync(cancellationToken).ConfigureAwait(false),
                KernelTools.Verdict => await Review.ReviewCatalog.DeskOf(_scope).AnswerAsync(_scope, operation, document.RootElement, cancellationToken).ConfigureAwait(false),

                // The child runs within the operation, between its start and its outcome (plan revision 52, T1).
                KernelTools.Task => await new Subagents.ChildRun(_scope, operation, request.Child).PlanAsync(document.RootElement, cancellationToken).ConfigureAwait(false),

                // An MCP tool's search and call run between the operation's start and its outcome (plan revision 112, C11).
                KernelTools.McpSearch => await new Mcp.McpCalls(_scope).SearchAsync(operation, document.RootElement, cancellationToken).ConfigureAwait(false),
                KernelTools.McpCall => await new Mcp.McpCalls(_scope).CallAsync(operation, request, cancellationToken).ConfigureAwait(false),

                // A GitHub request is sent by the Host between the operation's start and its outcome (plan revision 114, C13).
                KernelTools.GitHub => await new GitHub.GitHubCalls(_scope).SendAsync(operation, request, cancellationToken).ConfigureAwait(false),

                // The desktop's preview is asked between the operation's start and its outcome (P9.0, plan revision 167).
                KernelTools.Preview => await new Preview.PreviewCalls(_scope).RunAsync(operation, document.RootElement, cancellationToken).ConfigureAwait(false),

                // A mockup is stored by the Host and shown on the session's board between the operation's start and its outcome (2026-12-10).
                KernelTools.Mockup => await new Preview.MockupCalls(_scope).RunAsync(operation, document.RootElement, cancellationToken).ConfigureAwait(false),

                // A summary the harness accepted is recorded as it was given; its result is that summary (plan revision 48, R1).
                KernelTools.SubmitSummary => new KernelPlan([], document.RootElement.Clone()),
                _ => await new ArtifactCalls(_scope).PlanAsync(document.RootElement).ConfigureAwait(false),
            };
        }
        catch (ToolException refused)
        {
            await FailAsync(operation, request, refused).ConfigureAwait(false);
            return;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopped part-way. A call that can change something outside the journal may have done so (audit 2026-12-02 K1).
            await _scope.Journal.AppendAsync(new OpCancelled(operation.Id, MayChange(request) ? EffectCertainty.Unknown : EffectCertainty.None)).ConfigureAwait(false);
            return;
        }
        catch (Exception unanswered) when (Sends(request.Entry.Name) && !Turns.Unexpected.IsFatal(unanswered))
        {
            await FailSentAsync(operation, request, unanswered).ConfigureAwait(false);
            return;
        }

        ToolFailure? failure = planned.Failure is { } failed ? Told(failed) : null;
        BlobReference stored = await StoreAsync(new ToolReceipt(request.Skill is null ? request.Entry.Name : Skills.SkillReads.ReceiptTool, EffectCertainty.None, failure, null, [], planned.Result)).ConfigureAwait(false);
        try
        {
            EventPayload outcome = failure is null
                ? new OpSucceeded(operation.Id, stored.Digest, EffectCertainty.None)
                : new OpFailed(operation.Id, stored.Digest, EffectCertainty.None, failure.Code);
            await _scope.Journal.AppendAsync([.. planned.Events, outcome, .. planned.AfterOutcome]).ConfigureAwait(false);
        }
        catch (JournalException refused) when (IsRuleRefusal(refused.Code) || (refused.Code == ErrorCodes.ConcurrencyConflict && string.Equals(request.Entry.Name, KernelTools.Memory, StringComparison.Ordinal)))
        {
            await FailAsync(operation, request, refused).ConfigureAwait(false);
        }
    }

    /// <summary>Whether the Kernel's run of <paramref name="tool"/> sends a request off the machine: <c>github</c> and <c>mcp_call</c>.</summary>
    private static bool Sends(string tool) => tool is KernelTools.GitHub or KernelTools.McpCall;

    /// <summary>
    /// Whether the call can change something outside the journal: a GitHub write, an MCP tool the owner did not grant as a read, a
    /// subagent that implements. A read changes nothing, however it ends.
    /// </summary>
    private static bool MayChange(OperationRequest request) => request.Entry.Name switch
    {
        KernelTools.GitHub => request.ExternalWrite,
        KernelTools.McpCall => request.Effect != ToolEffect.Read,
        KernelTools.Task => request.MutatesWorkspace,
        _ => false,
    };

    /// <summary>
    /// Whether a failure of a request says it never left: the Host refused it by its rules (policy, validation, containment), or no
    /// connection came about. Anything else may have failed after the request reached its server.
    /// </summary>
    private static bool NothingSent(Exception failed) =>
        failed is Ag1Exception { Code.Class: ErrorClass.Policy or ErrorClass.Validation or ErrorClass.Containment }
        || (failed is Ag1Exception known && (known.Code == ErrorCodes.EgressNameNotResolved || known.Code == ErrorCodes.EgressConnectFailed));

    /// <summary>
    /// Settles a call whose request was sent and whose answer did not arrive (SI-12; audit 2026-12-02 K1): a change that may have
    /// been made is interrupted with its effect unknown, never reported as not done; a read, or a request that never left, fails
    /// with the failure's code and no effect.
    /// </summary>
    private async Task FailSentAsync(OperationRecord operation, OperationRequest request, Exception failed)
    {
        if (MayChange(request) && !NothingSent(failed))
        {
            await _scope.Journal.AppendAsync(new OpInterrupted(operation.Id, EffectCertainty.Unknown)).ConfigureAwait(false);
            return;
        }

        await FailAsync(operation, request, failed as Ag1Exception ?? new ToolException(ErrorCodes.Unspecified, $"The request failed ({failed.GetType().Name}): {failed.Message}", failed)).ConfigureAwait(false);
    }

    /// <summary>
    /// A refusal the task-state and todo rules give a call: the change is not allowed. Exactly the codes those rules
    /// raise for what a call asks. Anything else (fencing, storage, an id that already exists, an operation that cannot
    /// settle) is a fault of the harness, not of the call, and propagates.
    /// </summary>
    private static bool IsRuleRefusal(ErrorCode code) =>
        code == ErrorCodes.PayloadInvalid || code == ErrorCodes.ProjectionCapacity || code == ErrorCodes.PreconditionViolated
        || code == ErrorCodes.EntityNotFound;

    /// <summary>
    /// The failure a Kernel tool's call is told (2026-12-10). The journal's codes for an id it does not have and for a change its state
    /// does not allow are of the class Bug, which is right for the harness: its own events must never break them, and an event that
    /// does is a fault, whoever made it. A call that names an item the list has not got, or a change its rules refuse, is the model's
    /// ordinary mistake, and the model was told "Bug" for it. Its receipt shows the class of what it is, Validation for an id that names
    /// nothing and Conflict for a state the change does not fit; the code, the event's error code and the exception are unchanged.
    /// </summary>
    private static ToolFailure Told(Ag1Exception refused)
    {
        var failure = ToolFailure.From(refused);
        return refused.Code == ErrorCodes.EntityNotFound ? failure with { Class = ErrorClass.Validation }
            : refused.Code == ErrorCodes.PreconditionViolated ? failure with { Class = ErrorClass.Conflict }
            : failure;
    }

    private static ToolException Invalid(string message) => new(ErrorCodes.ToolArgumentsInvalid, message);

    private static string? Text(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static TaskEntryId EntryId(JsonElement arguments, string name) =>
        TaskEntryId.TryParse(Text(arguments, name), out TaskEntryId id) ? id : throw Invalid($"{name} is not a task-state entry id (ent_...).");

    private static TaskEntryId? OptionalEntryId(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out _) ? EntryId(arguments, name) : null;

    private static IReadOnlyList<string>? Sources(JsonElement arguments) =>
        arguments.TryGetProperty("sources", out JsonElement sources) ? [.. sources.EnumerateArray().Select(static source => source.GetString()!)] : null;

    /// <summary>K4: every <c>file:</c> reference names the file as the contained dry run found it.</summary>
    public static void RequireFiles(JsonElement arguments, IReadOnlyDictionary<string, string?>? verified)
    {
        foreach ((string path, string sha256) in KernelTools.FileReferences(arguments))
        {
            string? found = verified is null ? null : verified.GetValueOrDefault(path);
            // When the files could not be checked nothing was found, and no reference resolves.
            if (!string.Equals(found, sha256, StringComparison.Ordinal))
            {
                string why = verified is null ? "the files could not be checked" : found is null ? "no such file" : "the file now has sha256 " + found;
                throw new ToolException(ErrorCodes.ReferenceUnresolved, $"The reference file:{path}@sha256:{sha256} does not resolve: {why}. Read the file again and cite it as it is.");
            }
        }
    }

    private KernelPlan PlanTaskState(JsonElement arguments, IReadOnlyDictionary<string, string?>? verified)
    {
        RequireFiles(arguments, verified);
        switch (Text(arguments, "op"))
        {
            case "add":
                var added = new TaskAdded(
                    TaskEntryId.New(_scope.Ports.Ids),
                    CognitionJson.Parse<TaskEntryKind>(Text(arguments, "kind")) ?? throw Invalid("kind is not a task-state kind."),
                    Text(arguments, "statement")!,
                    Sources(arguments) ?? [],
                    CognitionJson.Parse<Confidence>(Text(arguments, "confidence")),
                    Text(arguments, "reason"));
                return new KernelPlan([added], CognitionJson.Entry(new TaskEntry(added.EntryId, added.Kind, added.Statement, added.Confidence, added.Reason, added.Sources, TaskEntryStatus.Active, null)));
            case "update":
                var updated = new TaskUpdated(EntryId(arguments, "id"), Text(arguments, "statement"), CognitionJson.Parse<Confidence>(Text(arguments, "confidence")), Text(arguments, "reason"), Sources(arguments));
                return new KernelPlan([updated], Shown(updated.EntryId, entry => entry with
                {
                    Statement = updated.Statement ?? entry.Statement,
                    Confidence = updated.Confidence ?? entry.Confidence,
                    Reason = updated.Reason ?? entry.Reason,
                    Sources = updated.Sources ?? entry.Sources,
                }));
            case "resolve":
                TaskEntryId resolved = EntryId(arguments, "id");
                return new KernelPlan([new TaskResolved(resolved)], Shown(resolved, static entry => entry with { Status = TaskEntryStatus.Resolved }));
            case "supersede":
                TaskEntryId replaced = EntryId(arguments, "id");
                TaskEntryId by = EntryId(arguments, "by");
                return new KernelPlan([new TaskSuperseded(replaced, by)], Shown(replaced, entry => entry with { Status = TaskEntryStatus.Superseded, SupersededBy = by }));
            case "set_focus":
                var focus = new TaskFocusSet(
                    Text(arguments, "objective"), Text(arguments, "phase"), Text(arguments, "subgoal"), Text(arguments, "next_action"),
                    OptionalEntryId(arguments, "blocker_id"), OptionalEntryId(arguments, "checkpoint_id"));
                return new KernelPlan([focus], CognitionJson.Focus(focus));
            default:
                return new KernelPlan([], CognitionJson.State(State));
        }
    }

    /// <summary>A todo call's events, refused whole when it marks a step of an accepted plan done that is not, or cancels one (2026-12-10).</summary>
    private KernelPlan PlanTodo(JsonElement arguments, Goals.StepFacts? steps)
    {
        KernelPlan planned = new TodoCalls(State, _scope.Ports.Ids).Plan(arguments);
        Goals.StepGate.Require(_scope.Record, planned.Events, steps);
        return planned;
    }

    /// <summary>The entry as the change leaves it; an entry the session does not have is shown as asked, and the journal refuses it.</summary>
    private JsonElement Shown(TaskEntryId id, Func<TaskEntry, TaskEntry> change) =>
        CognitionJson.Entry(State.Entry(id) is { } entry ? change(entry) : new TaskEntry(id, TaskEntryKind.None, string.Empty, null, null, [], TaskEntryStatus.None, null));

    /// <summary>Settles a started operation <c>op.failed</c> with <paramref name="refused"/>, its effect None.</summary>
    public async Task FailAsync(OperationRecord operation, OperationRequest request, Ag1Exception refused)
    {
        ToolFailure failure = Told(refused);
        BlobReference stored = await StoreAsync(new ToolReceipt(request.Entry.Name, EffectCertainty.None, failure, null, [], JsonDocument.Parse("{}").RootElement.Clone())).ConfigureAwait(false);
        await _scope.Journal.AppendAsync(new OpFailed(operation.Id, stored.Digest, EffectCertainty.None, failure.Code)).ConfigureAwait(false);
    }

    private Task<BlobReference> StoreAsync(ToolReceipt receipt) => ReceiptStore.StoreAsync(_scope.Ports.Blobs, ToolReceiptCodec.Encode(receipt));
}
