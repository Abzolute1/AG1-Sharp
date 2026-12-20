using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Undo;

/// <summary>
/// The owner's undo of one write or edit (design spec P4.4 contract 18; plan revision 50,
/// design notes U1 to U7). The before-image is the change's own <c>before</c> stream;
/// what can be refused is refused before anybody is asked, the file is compared with the change's after-image in T1,
/// the owner is asked, and the restore is an operation of its own, decided by the policy as every write is and
/// started in the journal before the file is touched. The approval is spent with the outcome, in one batch.
/// </summary>
internal sealed class UndoRun
{
    /// <summary>What the journal calls the check before the question (U3).</summary>
    public const string DigestKind = "undo.digest";

    /// <summary>What the journal calls the restore (U3).</summary>
    public const string RestoreKind = "undo.restore";

    /// <summary>About the largest before-image one restore carries: three quarters of the argument limit, less room for the rest (U8).</summary>
    public const int MaxImageBytes = (CanonicalJson.MaxInputBytes - 4_096) / 4 * 3;

    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;

    public UndoRun(ExecutionScope scope)
    {
        _scope = scope;
        _executor = new OperationExecutor(scope);
    }

    private SessionRecord Record => _scope.Record;

    /// <summary>
    /// Undoes <paramref name="operation"/> of the session <paramref name="journal"/> holds, between its turns: refused before anybody is
    /// asked when the session is not active or the change cannot be undone, then run under the session's last turn, as the effect
    /// resolver's probes are (U5), under the policy as it stands now.
    /// </summary>
    public static async Task<EventPayload> StartAsync(SessionJournal journal, KernelPorts ports, KernelOptions options, IApprovalPresenter presenter, OperationId operation, Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, CancellationToken cancellationToken)
    {
        SessionRecord record = journal.Record;
        if (record.State != SessionState.Active)
        {
            throw new Ag1Exception(ErrorCodes.SessionNotActive, $"Session {record.SessionId} is {record.State}; nothing is undone until it is resumed.");
        }

        Change change = await FindAsync(record, ports.Blobs, operation, cancellationToken).ConfigureAwait(false);
        ToolHostEnvironment environment = await ports.ToolHost.DescribeAsync(record.SessionId, record.WorkspaceId, cancellationToken).ConfigureAwait(false);
        (PolicyDocument policy, _) = await PolicyReader.LoadAsync(ports.Reader, cancellationToken).ConfigureAwait(false);
        if (policy.Revision != record.PolicyRevision)
        {
            await journal.AppendAsync(new SessionPolicyChanged(policy.Revision)).ConfigureAwait(false);
        }

        var scope = new ExecutionScope(journal, ports, options, presenter, policy, environment, record.Turns[^1].Id, new PolicyWatch());
        return await new UndoRun(scope).RunAsync(change, ask, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What the change being undone did to its file, as its receipt records it.</summary>
    public sealed record Change(OperationRecord Operation, string Tool, string Path, Sha256Digest After, Sha256Digest? Before, byte[]? Image);

    /// <summary>The change <paramref name="id"/> made, refused with <see cref="ErrorCodes.UndoNotPossible"/> when it cannot be undone (U2).</summary>
    public static async Task<Change> FindAsync(SessionRecord record, IBlobStore blobs, OperationId id, CancellationToken cancellationToken)
    {
        OperationRecord operation = record.FindOperation(id)
            ?? throw Refuse($"Session {record.SessionId} has no operation {TypedId.Format(id)}.");
        if (operation.Kind is not ("write" or "edit") || operation.State != OperationState.Succeeded || operation.ResultDigest is not { } result)
        {
            throw Refuse($"Only a write or an edit that succeeded is undone; {TypedId.Format(id)} is a {operation.Kind} operation, {operation.State}.");
        }

        if (operation.UndoOutcome is { } outcome)
        {
            throw Refuse($"{TypedId.Format(id)} was undone once already ({outcome}); a change is undone at most once.");
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(blobs, result, cancellationToken).ConfigureAwait(false);
        if (receipt is not { Effect: EffectCertainty.Committed, Target: { After: { } after } target })
        {
            throw Refuse($"The receipt of {TypedId.Format(id)} names no file it changed.");
        }

        if (target.Before is not { } before)
        {
            return new Change(operation, receipt.Tool, target.Path, after, Before: null, Image: null);
        }

        // A zero-byte file has no stream. Its recorded digest still identifies the exact
        // bytes to put back. Keep this distinct from a missing file (null above), and never
        // infer an empty image when the receipt names any other digest or a mismatched stream.
        if (receipt.FindStream(ToolStreams.Before) is null && before == Sha256Digest.Compute([]))
        {
            return new Change(operation, receipt.Tool, target.Path, after, before, []);
        }

        // The before-image is the change's own stream (U1); the blob store checks the bytes against their digest.
        byte[] image = receipt.FindStream(ToolStreams.Before) is { } stream && stream.Sha256 == before
            ? await ReceiptStore.ReadAsync(blobs, before, cancellationToken).ConfigureAwait(false)
            : throw Refuse($"The image of '{target.Path}' before {TypedId.Format(id)} was not kept.");
        return new Change(operation, receipt.Tool, target.Path, after, before, image);
    }

    /// <summary>
    /// Undoes <paramref name="change"/>: the check, the owner's question, the restore, and the outcome with the approval.
    /// Returns the outcome; a refusal before the question is <see cref="ErrorCodes.UndoNotPossible"/>, and a denial is
    /// <paramref name="ask"/>'s exception. Either changes nothing.
    /// </summary>
    public async Task<EventPayload> RunAsync(Change change, Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, CancellationToken cancellationToken)
    {
        if (GoalMachine.IsPlanned(_scope.Phase))
        {
            throw Refuse($"The session's goal is being planned, and nothing is written while it is; undo {TypedId.Format(change.Operation.Id)} once the plan is accepted or the goal is cancelled.");
        }

        // The policy decides the restore as it decides every write; a restore it would deny is not asked about (U2, U4).
        string attempt = "undo-" + TypedId.Format(change.Operation.Id) + "-" + Record.Version.Value.ToString(CultureInfo.InvariantCulture);
        OperationRequest restoreRequest = RestoreRequest(change, attempt);
        if (restoreRequest.ArgsCanonical.Length > CanonicalJson.MaxInputBytes)
        {
            // One call's arguments are at most 1 MiB of JSON (AG1-CJ1), and the content goes in them as base64 (U8).
            throw Refuse(FormattableString.Invariant($"The image of '{change.Path}' before {TypedId.Format(change.Operation.Id)} is {change.Image!.Length} bytes, more than one restore carries (about {MaxImageBytes / 1024} KiB); this change cannot be undone. Nothing was asked or changed."));
        }

        PolicyDecision decision = PolicyEngine.Decide(
            new PolicyState(_scope.Mode, Record.Tainted, _scope.Presenter.IsAttached, Goals.BudgetGate.OnlyVerificationRemains(Record, _scope.Ports.Time), _scope.Policy.Rules),
            new ActionFacts(RestoreKind, ToolEffect.WriteWorkspace, ContainmentTier.Write, Egress: false, DurableState.Workspace, _scope.PolicyPhase, VerificationClass: true, OriginSeenThisSession: false, restoreRequest.RuleArguments));
        if (decision is PolicyDecision.Deny denied)
        {
            throw Refuse($"The policy denies the restore of '{change.Path}' ({denied.Reason}); nothing was asked or changed.");
        }

        Sha256Digest? now = await DigestAsync(attempt, change.Path, cancellationToken).ConfigureAwait(false);
        if (now != change.After)
        {
            throw Refuse(now is null
                ? $"'{change.Path}' no longer exists, so it is not the file {TypedId.Format(change.Operation.Id)} left; nothing was asked or changed."
                : $"'{change.Path}' has changed since {TypedId.Format(change.Operation.Id)}; an undo restores only the file that change left. Nothing was asked or changed.");
        }

        ControlConsumption granted = await ask(Question(change, asksAgain: decision is PolicyDecision.Ask), cancellationToken).ConfigureAwait(false);
        OperationRecord restore = await _executor.RunAsync(restoreRequest, cancellationToken).ConfigureAwait(false);
        EventPayload outcome = restore is { State: OperationState.Succeeded, Effect: EffectCertainty.Committed }
            ? new UndoCompleted(change.Operation.Id, change.Before ?? Sha256Digest.Zero, change.After)
            : restore.Effect == EffectCertainty.None
                ? new UndoNotApplied(change.Operation.Id, Why(restore))
                : throw new Ag1Exception(ErrorCodes.UndoNotPossible, $"The restore of '{change.Path}' ended {restore.State} and may have changed it; read the file before anything else. The undo has no outcome recorded.");
        await _scope.Journal.AppendAsync(new ApprovalControlConsumed(granted.ApprovalId, granted.ActionDigest), outcome).ConfigureAwait(false);
        return outcome;
    }

    private static Ag1Exception Refuse(string message) => new(ErrorCodes.UndoNotPossible, message);

    private static string Why(OperationRecord restore) => restore.State switch
    {
        OperationState.Denied => $"the restore was denied ({restore.Reason})",
        OperationState.Failed => $"the restore failed ({restore.Reason}); nothing was written",
        _ => $"the restore ended {restore.State}; nothing was written",
    };

    private OwnerQuestion Question(Change change, bool asksAgain) => new(
        ApprovalSubjects.Undo,
        OwnerDecisionDigest.Undo(change.Operation.Id, change.After),
        Record.PolicyRevision,
        Fields(change, asksAgain));

    private static List<ApprovalField> Fields(Change change, bool asksAgain)
    {
        List<ApprovalField> fields =
        [
            new("Decision", change.Image is null ? "undo: the file is removed, since the change created it" : "undo: the file gets back its content from before the change"),
            new("Change", TypedId.Format(change.Operation.Id) + ": " + change.Tool),
            new("File", change.Path),
            new("Now", "sha256 " + Hex(change.After) + ", as the change left it"),
            new("Restored", change.Image is null ? "removed" : FormattableString.Invariant($"sha256 {Hex(change.Before!.Value)}, {change.Image.Length} bytes")),
            new("Not undone", "a directory the change created is left in place"),
        ];
        if (asksAgain)
        {
            fields.Add(new("Then", "this session's mode asks before every write: you are asked again for the write itself"));
        }

        return fields;
    }

    private async Task<Sha256Digest?> DigestAsync(string attempt, string path, CancellationToken cancellationToken)
    {
        JsonElement arguments = CognitionJson.Build(writer =>
        {
            writer.WriteStartArray("paths");
            writer.WriteStringValue(path);
            writer.WriteEndArray();
        });
        OperationRecord checkedFile = await _executor.RunAsync(Request(DigestKind, KernelTools.DigestEntry, attempt + "-digest", arguments, ToolEffect.Read, ContainmentTier.ReadOnly, target: null), cancellationToken).ConfigureAwait(false);
        if (checkedFile is not { State: OperationState.Succeeded, ResultDigest: { } digest })
        {
            throw Refuse($"'{path}' could not be read to compare it with what the change left ({checkedFile.State}, {checkedFile.Reason}); nothing was asked or changed.");
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(_scope.Ports.Blobs, digest, cancellationToken).ConfigureAwait(false);
        return receipt.Data.TryGetProperty("files", out JsonElement files) && files.ValueKind == JsonValueKind.Array && files.GetArrayLength() == 1
            && files[0].TryGetProperty("sha256", out JsonElement sha) && sha.ValueKind == JsonValueKind.String && Sha256Digest.TryParse("sha256:" + sha.GetString(), out Sha256Digest found)
            ? found
            : null;
    }

    private static OperationRequest RestoreRequest(Change change, string attempt)
    {
        JsonElement arguments = CognitionJson.Build(writer =>
        {
            writer.WriteString("path", change.Path);
            writer.WriteString("expectedSha256", Hex(change.After));
            if (change.Image is { } image)
            {
                writer.WriteString("contentBase64", Convert.ToBase64String(image));
            }
        });
        var target = new TargetChange(change.Path, change.After, change.Before ?? Sha256Digest.Zero);
        return Request(RestoreKind, KernelTools.RestoreEntry, attempt + "-restore", arguments, ToolEffect.WriteWorkspace, ContainmentTier.Write, target) with
        {
            Describe = () => Fields(change, asksAgain: false),
        };
    }

    private static OperationRequest Request(string kind, ToolCatalogEntry entry, string callId, JsonElement arguments, ToolEffect effect, ContainmentTier tier, TargetChange? target) => new(
        kind,
        entry,
        callId,
        System.Text.Encoding.UTF8.GetBytes(arguments.GetRawText()),
        effect,
        tier,
        MutatesWorkspace: effect == ToolEffect.WriteWorkspace,
        entry.TimeoutMsDefault,
        new Dictionary<string, string>(StringComparer.Ordinal),
        target,
        Describe: static () => []);

    private static string Hex(Sha256Digest digest) => digest.ToString()["sha256:".Length..];
}
