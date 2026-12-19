using System.Globalization;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Context;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Execution;

/// <summary>
/// Says what the model is told about a tool call, from the journal alone: the call's operation is found by the
/// idempotency key that the call's own id and arguments give, and its recorded outcome is put into words. The
/// same code answers while a turn runs and when the history is rebuilt after a restart, so the two can never
/// tell the model different things.
/// </summary>
internal sealed class ToolResultResolver
{
    /// <summary>The longest id of a model's call that is used.</summary>
    public const int MaxCallIdLength = 256;

    private readonly SessionRecord _record;
    private readonly IToolCatalog _catalog;
    private readonly IBlobStore _blobs;
    private readonly KnownStates _states = new();

    public ToolResultResolver(SessionRecord record, IToolCatalog catalog, IBlobStore blobs)
    {
        _record = record;
        _catalog = catalog;
        _blobs = blobs;
    }

    /// <summary>The skills the session's turn is given now, for the line a missed skill read gets (skills of 2026-12-10); none for a child.</summary>
    public Func<Skills.SkillShelf?>? Shelf { get; init; }

    /// <summary>
    /// The id a model's call is keyed by (audit 2026-12-02 K9): its own id with the turn's request that made it, since a server may
    /// give the calls of every answer the same ids (<c>call_0</c>), and a call of a later answer is never the call of an earlier one.
    /// It stays within the 256 characters a key's call id may have: a longer id is given by its SHA-256.
    /// </summary>
    public static string KeyCallId(string callId, int request) => ActionDigests.KeyedCallId(callId, request);

    /// <summary>
    /// The operation the call <paramref name="callId"/> of request <paramref name="request"/> of a turn became, with the arguments given;
    /// null when it became none. An operation a build before K9 keyed by the call's id alone is found by that key.
    /// </summary>
    public OperationRecord? Find(TurnId turn, string callId, int request, string tool, ReadOnlySpan<byte> argsCanonical)
    {
        Sha256Digest args = ActionDigests.ComputeArgsDigest(tool, argsCanonical);
        return _record.FindByKey(ActionDigests.ComputeIdempotencyKey(_record.SessionId, turn, KeyCallId(callId, request), args))
            ?? _record.FindByKey(ActionDigests.ComputeIdempotencyKey(_record.SessionId, turn, callId, args));
    }

    /// <summary>What the model is told of <paramref name="call"/>, made in request <paramref name="request"/> of <paramref name="turn"/>.</summary>
    public async Task<ToolResult> ResolveAsync(TurnId turn, ToolCallBlock call, int request, CancellationToken cancellationToken)
    {
        // No operation exists for a call that never passed the tool's schema (P3.4 contract 6).
        if (!_catalog.TryPrepare(call.Name, call.Arguments, out PreparedToolCall? prepared, out ToolFailure? invalid))
        {
            return new ToolResult(Envelope.HarnessSource, null, Line(invalid), IsError: true);
        }

        if (call.Id.Length is 0 or > MaxCallIdLength)
        {
            return new ToolResult(Envelope.HarnessSource, null, Line(Fail(ErrorCodes.ToolArgumentsInvalid, "The tool call has no usable id.")), IsError: true);
        }

        string tool = prepared.Entry.Name;
        OperationRecord? operation = Find(turn, call.Id, request, tool, prepared.ArgsCanonical.Span);
        if (operation is null && prepared.PreviewArgsCanonical is { } preview)
        {
            // The change itself was never proposed. If its dry run failed, that failure is the call's result.
            operation = Find(turn, call.Id, request, tool, preview.Span) is { State: not OperationState.Succeeded } dryRun ? dryRun : null;
        }

        if (operation is null)
        {
            return NotRun();
        }

        // A command the sandbox stopped and that was offered again with full rights (2026-12-03): the second run's result when it
        // ran, else the first's, each under one line that says which.
        if (string.Equals(tool, FullRights.Shell, StringComparison.Ordinal)
            && (FindExact(turn, FullRights.CallIdOf(KeyCallId(call.Id, request)), tool, prepared.ArgsCanonical.Span)
                ?? FindExact(turn, FullRights.CallIdOf(call.Id), tool, prepared.ArgsCanonical.Span)) is { } second)
        {
            bool ran = second.State is OperationState.Succeeded or OperationState.Failed;
            ToolResult shown = await DescribeAsync(prepared.Entry, ran ? second : operation, cancellationToken).ConfigureAwait(false);
            return shown with { Content = FullRights.Line(second) + shown.Content + (ran ? FullRights.GitHubNote(shown.Content) : string.Empty) };
        }

        ToolResult described = await DescribeAsync(prepared.Entry, operation, cancellationToken).ConfigureAwait(false);
        if (operation is { State: OperationState.Failed, ResultDigest: { } digest }
            && string.Equals(tool, KnownStates.Write, StringComparison.Ordinal)
            && string.Equals((await ReceiptStore.LoadAsync(_blobs, digest, cancellationToken).ConfigureAwait(false)).Error?.Code, ErrorCodes.PathCasMismatch.Value, StringComparison.Ordinal))
        {
            // A write said its file was new and the session had read or written it (review of 2026-12-10): the model is told so.
            described = described with { Content = described.Content + await _states.CreatedOverAsync(_record, _blobs, _catalog, call, operation.Id, cancellationToken).ConfigureAwait(false) };
        }

        if (operation.State is OperationState.Succeeded or OperationState.Failed
            && string.Equals(tool, FullRights.Shell, StringComparison.Ordinal)
            && call.Arguments.TryGetProperty("command", out System.Text.Json.JsonElement command)
            && command.ValueKind == System.Text.Json.JsonValueKind.String
            && Goals.StepChecks.Note(_record, command.GetString()!) is { Length: > 0 } note)
        {
            // A command that holds a standing step's check and is not it (2026-12-11): its result says that it did not count for the step.
            described = described with { Content = described.Content + (described.Content.EndsWith('\n') ? string.Empty : "\n") + note };
        }

        if (operation.State == OperationState.Failed && Skills.SkillNearMiss.Hint(tool, call.Arguments, Shelf?.Invoke()) is { } hint)
        {
            // A workspace read that was meant for a skill is told the exact form, in one line.
            described = described with { Content = described.Content + hint };
        }

        return described;
    }

    /// <summary>The operation keyed exactly by <paramref name="callId"/> in <paramref name="turn"/>, with the arguments given; null when none is.</summary>
    private OperationRecord? FindExact(TurnId turn, string callId, string tool, ReadOnlySpan<byte> argsCanonical) =>
        _record.FindByKey(ActionDigests.ComputeIdempotencyKey(_record.SessionId, turn, callId, ActionDigests.ComputeArgsDigest(tool, argsCanonical)));

    private static ToolFailure Fail(ErrorCode code, string message) => new(code.Value, code.Class, message);

    /// <summary>A check's receipt in one line, or that the run has none.</summary>
    private string ReceiptLine(OperationRecord operation) => _record.ReceiptOf(operation.Id) is { } receipt
        ? $"receipt {receipt.ReceiptId}: {receipt.Status}; {receipt.VerifierId}, exit code {receipt.ExitCode.ToString(CultureInfo.InvariantCulture)}; "
            + $"source revision before {receipt.SourceRevisionBefore}, after {receipt.SourceRevisionAfter}; output {receipt.OutputArtifact}"
            + (receipt.ReleasedLeases.Count == 0 ? string.Empty : "; released " + string.Join(", ", receipt.ReleasedLeases)) + "\n"

            // From the third failure of a rigorous check, its two ways on (2026-12-10).
            + Goals.RigorousEscalation.Options(_record.ActiveGoal, receipt)
        : "no verification receipt was recorded for this run\n";

    private static string Line(ToolFailure failure) => $"error: {failure.Class} ({failure.Code}): {failure.Message}\n";

    private static ToolResult NotRun() =>
        new(Envelope.HarnessSource, null, Line(Fail(ErrorCodes.ToolNotRun, "This call was not run: the turn ended before it was reached.")), IsError: true);

    /// <summary>What reading the target afterwards showed about a change whose outcome did not arrive.</summary>
    private static string Effect(OperationRecord operation) => operation switch
    {
        { Effect: EffectCertainty.None } => "Nothing was changed.",
        { Effect: EffectCertainty.Committed } => "The file was checked afterwards: the change was applied.",
        { HasTargetEvidence: true } => "The file was checked afterwards: it is neither as it was nor as the change intended. Read it before going on.",
        _ => "It is not known whether it had an effect; check before relying on it.",
    };

    /// <summary>
    /// For an interrupted <c>task</c> whose child recovery suspended: its id and the call that continues it (audit 2026-12-02 G7). The
    /// id is the operation's own, so the model is never asked to guess it.
    /// </summary>
    private string Resumable(ToolCatalogEntry entry, OperationRecord operation)
    {
        if (!string.Equals(entry.Name, KernelTools.Task, StringComparison.Ordinal)
            || _record.Subagents.Find(Subagents.SubagentIds.Of(operation.Id)) is not { State: "Suspended" } child)
        {
            return string.Empty;
        }

        string id = TypedId.Format(child.Spawned.SubagentId);
        string profile = child.Spawned.Profile == Contracts.Events.SubagentProfile.Implement ? "implement" : "explore";
        return $" Its subagent {id} was suspended with what it had found, and can go on: call task with {{\"profile\":\"{profile}\",\"prompt\":\"<what it should do now>\",\"resumeFrom\":\"{id}\"}}. "
            + "It keeps its own history and has what is left of its turns.";
    }

    /// <summary>
    /// The receipt in words. A command's output too long for its result is shown from the artifact that keeps it whole: its start,
    /// the lines that speak of failures, its end and the call that reads any part (2026-12-11).
    /// </summary>
    private async Task<string> RenderAsync(ToolCatalogEntry entry, OperationRecord operation, ToolReceipt receipt, Sha256Digest digest, CancellationToken cancellationToken)
    {
        if (!KeptOutput.Shows(entry))
        {
            return _catalog.Render(receipt, digest);
        }

        Contracts.Events.ArtifactRecorded? kept = KeptOutput.Of(_record, entry, operation.Id, receipt);
        bool lost = kept is null && await KeptOutput.LostAsync(_blobs, entry, receipt, cancellationToken).ConfigureAwait(false);
        string rendered = _catalog.Render(KeptOutput.Shown(receipt, kept, lost), digest);
        return kept is null ? rendered
            : rendered + (rendered.EndsWith('\n') ? string.Empty : "\n") + await KeptOutput.FormAsync(_blobs, kept, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ToolResult> DescribeAsync(ToolCatalogEntry entry, OperationRecord operation, CancellationToken cancellationToken)
    {
        if (operation is { State: OperationState.Succeeded or OperationState.Failed, ResultDigest: { } digest })
        {
            ToolReceipt receipt = await ReceiptStore.LoadAsync(_blobs, digest, cancellationToken).ConfigureAwait(false);
            if (Skills.SkillReads.Framed(receipt) is { } skill)
            {
                // A skill read is given in the skill's own frame, not the envelope of untrusted content (skills of 2026-12-10).
                return new ToolResult(Skills.SkillFrame.Source, operation.Id, skill, IsError: false) { Tool = entry.Name, BudgetBytes = entry.ResultBudgetBytes, Receipt = digest };
            }

            string rendered = await RenderAsync(entry, operation, receipt, digest, cancellationToken).ConfigureAwait(false);
            if (string.Equals(entry.Name, KernelTools.Check, StringComparison.Ordinal) && !string.Equals(operation.Kind, KernelTools.CheckRefusedKind, StringComparison.Ordinal))
            {
                // The model's result is the receipt, the status first (plan revision 40, C4).
                rendered = ReceiptLine(operation) + rendered;
            }

            return new ToolResult(Mcp.McpCalls.EnvelopeSource(entry.Name, receipt) ?? GitHub.GitHubCalls.EnvelopeSource(entry.Name, receipt) ?? Envelope.ToolSource(entry.Name), operation.Id, rendered, IsError: operation.State == OperationState.Failed || receipt.ShellExitCode() is < 0 or > 0)
            {
                Tool = entry.Name,
                BudgetBytes = entry.ResultBudgetBytes,
                Receipt = digest,
                File = _catalog.SourceOf(receipt),
                WebSources = _catalog.WebSourcesOf(receipt),
                Images = string.Equals(entry.Name, KernelTools.Preview, StringComparison.Ordinal) ? Preview.PreviewCalls.ImagesOf(receipt) : [],
            };
        }

        if (operation.State == OperationState.Denied && Domain.Policy.AccessLevels.IsWebTool(entry.Name))
        {
            // The web tools' denials in plain words, no internal reason (2026-12-03): what happened and what the user can change.
            return new ToolResult(Envelope.HarnessSource, operation.Id, "error: " + RefusalWords.Denied(entry.Name, operation.Reason) + "\n", IsError: true);
        }

        // Every other refusal keeps its stable code and says, in plain words, what to do next (row D-P8-103).
        ToolFailure? outcome = operation.State switch
        {
            OperationState.Denied => Fail(ErrorCodes.ActionDenied, RefusalWords.Denied(entry.Name, operation.Reason)),
            OperationState.Expired => Fail(ErrorCodes.ApprovalExpired, RefusalWords.Expired),
            OperationState.Voided => Fail(ErrorCodes.ApprovalStale, RefusalWords.Voided(operation.Reason)),
            OperationState.Cancelled => Fail(ErrorCodes.ToolCancelled, "The action was cancelled. " + Effect(operation)),
            OperationState.Interrupted => Fail(ErrorCodes.ToolInterrupted, "The action was interrupted before its outcome arrived. " + Effect(operation) + Resumable(entry, operation)),

            // A started operation may have done what it was sent to do; it is never reported as not run (audit 2026-12-02 K1).
            OperationState.Started => Fail(ErrorCodes.ToolInterrupted, "The action started and its outcome was never recorded. It is not known whether it had an effect; check before relying on it."),

            // Its start is journaled before anything is sent (SI-12), so an authorized operation that never started sent nothing.
            OperationState.Authorized => Fail(ErrorCodes.ToolNotRun, "The action was authorized, but it ended before it started: nothing was sent and nothing was changed."),
            _ => null,
        };
        return outcome is null ? NotRun() : new ToolResult(Envelope.HarnessSource, operation.Id, Line(outcome), IsError: true);
    }
}
