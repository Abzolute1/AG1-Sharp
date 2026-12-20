using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Host.Events;

/// <summary>
/// What became of a session's tool calls (plan revision 74, C17), read from its operations' events. A call is linked to
/// its operation exactly as the Kernel links them, by <see cref="ActionDigests.ComputeIdempotencyKey"/> over the call's
/// id keyed by the request whose answer made it (<see cref="ActionDigests.KeyedCallId"/>, audit 2026-12-02 K9), or by its id
/// alone for an operation of a build before that, and over its own arguments; a call the catalog refuses never became an
/// operation, and the catalog says why.
/// </summary>
internal sealed class CallLinks
{
    private static readonly string[] TellingArguments = ["path", "command", "pattern", "query", "glob", "name", "url"];
    private const string FullRightsDetail = "the sandbox blocked this command; this is the full-rights replay";

    private readonly Dictionary<Sha256Digest, OperationId> _byKey = [];
    private readonly HashSet<OperationId> _fullAccess = [];
    private readonly Dictionary<OperationId, (string Outcome, string? Detail)> _ends = [];
    private readonly Dictionary<OperationId, Sha256Digest> _receipts = [];
    private readonly Dictionary<OperationId, Sha256Digest> _mcpResponses = [];
    private readonly Dictionary<TurnId, List<RecordedMessage>> _recorded = [];
    private readonly Dictionary<TurnId, IReadOnlyList<AssistantMessage>> _answers = [];
    private readonly Dictionary<OperationId, DateTimeOffset> _startedAt = [];
    private readonly Dictionary<OperationId, DateTimeOffset> _endedAt = [];

    /// <summary>
    /// Takes in one event of the session's stream; <paramref name="at"/>, its journal time, times each operation from its
    /// <c>op.started</c> to its end (2026-12-10), so that a call says how long it ran.
    /// </summary>
    public void Collect(EventPayload payload, DateTimeOffset? at = null)
    {
        if (at is { } when)
        {
            Time(payload, when);
        }

        switch (payload)
        {
            case OpProposed proposed:
                if (proposed.Tier == Domain.Containment.ContainmentTier.HostControl)
                {
                    _fullAccess.Add(proposed.OperationId);
                }

                _byKey[proposed.IdempotencyKey] = proposed.OperationId;
                _ends[proposed.OperationId] = (CallOutcomes.Running, null);
                break;
            case OpSucceeded succeeded:
                _ends[succeeded.OperationId] = (CallOutcomes.Done, null);
                _receipts[succeeded.OperationId] = succeeded.ResultDigest;
                break;
            case OpFailed failed:
                _ends[failed.OperationId] = (CallOutcomes.Failed, failed.ErrorCode);
                _receipts[failed.OperationId] = failed.ResultDigest;
                break;
            case OpDenied denied:
                _ends[denied.OperationId] = (CallOutcomes.Denied, denied.Reason);
                break;
            case OpExpired expired:
                _ends[expired.OperationId] = (CallOutcomes.Denied, "the approval expired");
                break;
            case OpVoided voided:
                _ends[voided.OperationId] = (CallOutcomes.Denied, voided.Reason.ToString());
                break;
            case OpCancelled cancelled:
                _ends[cancelled.OperationId] = (CallOutcomes.Cancelled, null);
                break;
            case OpInterrupted interrupted:
                // A worker can fail while the Host stays up. Only OpCancelled confirms a cancellation.
                _ends[interrupted.OperationId] = (CallOutcomes.Failed, ErrorCodes.ToolInterrupted.Value);
                break;
            case ArtifactRecorded { Selector: "mcp.response", OperationId: { } called } response:
                _mcpResponses[called] = response.Sha256;
                break;
            case ContextRecorded recorded:
                if (!_recorded.TryGetValue(recorded.TurnId, out List<RecordedMessage>? messages))
                {
                    messages = [];
                    _recorded[recorded.TurnId] = messages;
                }

                messages.AddRange(recorded.Messages);
                break;
        }
    }

    /// <summary>How long the operation ran, from its <c>op.started</c> to its end by the journal's times; null when it never started or has not ended.</summary>
    public long? RanMs(OperationId operation) =>
        _startedAt.TryGetValue(operation, out DateTimeOffset started) && _endedAt.TryGetValue(operation, out DateTimeOffset ended)
            ? Math.Max(0, (long)(ended - started).TotalMilliseconds)
            : null;

    /// <summary>The code an operation failed with, which its end keeps as its detail; null for any other end.</summary>
    private static string? CodeOf((string Outcome, string? Detail) end) => string.Equals(end.Outcome, CallOutcomes.Failed, StringComparison.Ordinal) ? end.Detail : null;

    private void Time(EventPayload payload, DateTimeOffset at)
    {
        switch (payload)
        {
            case OpStarted started:
                _startedAt[started.OperationId] = at;
                break;
            case OpSucceeded { OperationId: var id }:
                _endedAt[id] = at;
                break;
            case OpFailed { OperationId: var id }:
                _endedAt[id] = at;
                break;
            case OpCancelled { OperationId: var id }:
                _endedAt[id] = at;
                break;
            case OpInterrupted { OperationId: var id }:
                _endedAt[id] = at;
                break;
        }
    }

    /// <summary>The response an MCP call's operation kept whole as its artifact (images out of 2026-12-05); null for any other operation.</summary>
    public Sha256Digest? McpResponse(OperationId operation) => _mcpResponses.TryGetValue(operation, out Sha256Digest response) ? response : null;

    /// <summary>The tool calls of one recorded response, the answer to request <paramref name="request"/> of its turn, in order, with what became of each.</summary>
    public async Task<IReadOnlyList<(ConversationCallBody Call, Sha256Digest? Receipt)>> CallsAsync(SessionId sessionId, TurnId turnId, int request, bool turnEnded, IReadOnlyList<ModelEvent> events, IToolCatalog catalog, IBlobStore blobs, CancellationToken cancellationToken)
    {
        IReadOnlyList<ToolCallBlock>? checkedCalls = await RecordedCallsAsync(turnId, request, blobs, cancellationToken).ConfigureAwait(false);
        return Calls(sessionId, turnId, request, turnEnded, events, catalog, checkedCalls);
    }

    private IReadOnlyList<(ConversationCallBody Call, Sha256Digest? Receipt)> Calls(SessionId sessionId, TurnId turnId, int request, bool turnEnded, IReadOnlyList<ModelEvent> events, IToolCatalog catalog, IReadOnlyList<ToolCallBlock>? checkedCalls)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(catalog);
        var order = new List<(string Id, string Name)>();
        var arguments = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ModelEvent one in events)
        {
            if (one is ToolCallStart start)
            {
                order.Add((start.Id, start.Name));
                arguments[start.Id] = string.Empty;
            }
            else if (one is ToolCallArgsDelta delta && arguments.ContainsKey(delta.Id))
            {
                arguments[delta.Id] += delta.Delta;
            }
        }

        return [.. order.Select(call =>
        {
            string shown = arguments[call.Id];
            ToolCallBlock? effective = checkedCalls?.FirstOrDefault(checkedCall =>
                string.Equals(checkedCall.Id, call.Id, StringComparison.Ordinal)
                && string.Equals(checkedCall.Name, call.Name, StringComparison.Ordinal));
            // The journaled answer is what the Kernel actually executed and gave back to the model. Retain the raw
            // provider arguments for audit display, but link the outcome through the checked arguments when present.
            return Call(sessionId, turnId, request, turnEnded, call.Id, call.Name, shown, effective?.ArgumentsText ?? shown, catalog);
        })];
    }

    /// <summary>The effective calls from the journaled assistant answer; null for old or incomplete journals.</summary>
    private async Task<IReadOnlyList<ToolCallBlock>?> RecordedCallsAsync(TurnId turnId, int request, IBlobStore blobs, CancellationToken cancellationToken)
    {
        if (!_recorded.TryGetValue(turnId, out List<RecordedMessage>? messages))
        {
            return null;
        }

        if (!_answers.TryGetValue(turnId, out IReadOnlyList<AssistantMessage>? answers))
        {
            var decoded = new List<AssistantMessage>();
            foreach (RecordedMessage message in messages)
            {
                Stream content = await blobs.OpenReadAsync(message.Digest, cancellationToken).ConfigureAwait(false);
                await using (content.ConfigureAwait(false))
                {
                    using var bytes = new MemoryStream();
                    await content.CopyToAsync(bytes, cancellationToken).ConfigureAwait(false);
                    if (ModelCodec.DecodeMessage(bytes.ToArray()) is AssistantMessage answer)
                    {
                        decoded.Add(answer);
                    }
                }
            }

            answers = decoded;
            _answers[turnId] = answers;
        }

        return request > 0 && request <= answers.Count
            ? [.. answers[request - 1].Blocks.OfType<ToolCallBlock>()]
            : null;
    }

    private (ConversationCallBody, Sha256Digest?) Call(SessionId sessionId, TurnId turnId, int request, bool turnEnded, string id, string name, string shownText, string lookupText, IToolCatalog catalog)
    {
        string shown = shownText.Length <= ConversationLimits.MaxArgumentsLength ? shownText : shownText[..ConversationLimits.MaxArgumentsLength];
        JsonElement? parsed = Parse(shownText);
        string summary = parsed is { } json ? Summary(json) : string.Empty;
        if (Parse(lookupText) is not { } valid)
        {
            return (new ConversationCallBody(id, name, summary, shown, CallOutcomes.Refused, "the arguments are not valid JSON"), null);
        }

        if (!catalog.TryPrepare(name, valid, out PreparedToolCall? prepared, out ToolFailure? failure))
        {
            return (new ConversationCallBody(id, name, summary, shown, CallOutcomes.Refused, failure.Message), null);
        }

        // Keyed as the Kernel keys it: over the canonical arguments the catalog prepared, not the model's text (C21).
        if (Find(sessionId, turnId, request, id, prepared.Entry.Name, prepared.ArgsCanonical.Span) is { } operation && _ends.TryGetValue(operation, out (string Outcome, string? Detail) end))
        {
            // The Kernel's result resolver tells the model the one host-control replay of a sandbox-blocked shell call, rather
            // than its original contained failure. Do the same for conversation.read so a supervisor does not infer a loop from
            // an outcome the model never saw. The replay's id is a shared authority primitive, including its long-id fallback.
            if (string.Equals(prepared.Entry.Name, "shell", StringComparison.Ordinal)
                && (FindExact(sessionId, turnId, ActionDigests.FullRightsCallId(ActionDigests.KeyedCallId(id, request)), prepared.Entry.Name, prepared.ArgsCanonical.Span)
                    ?? FindExact(sessionId, turnId, ActionDigests.FullRightsCallId(id), prepared.Entry.Name, prepared.ArgsCanonical.Span)) is { } replay
                && _ends.TryGetValue(replay, out (string Outcome, string? Detail) replayEnd))
            {
                string? detail = replayEnd.Detail is null ? FullRightsDetail : FullRightsDetail + ": " + replayEnd.Detail;
                return (new ConversationCallBody(id, name, summary, shown, replayEnd.Outcome, detail, Operation: replay) { ElapsedMs = RanMs(replay), FullRights = true, ErrorCode = CodeOf(replayEnd) }, _receipts.TryGetValue(replay, out Sha256Digest replayReceipt) ? replayReceipt : null);
            }

            string? note = _fullAccess.Contains(operation) && name is "shell" or "job"
                ? (end.Detail is null ? "Full Access" : "Full Access · " + end.Detail)
                : end.Detail;
            return (new ConversationCallBody(id, name, summary, shown, end.Outcome, note, Operation: operation) { ElapsedMs = RanMs(operation), ErrorCode = CodeOf(end) }, _receipts.TryGetValue(operation, out Sha256Digest receipt) ? receipt : null);
        }

        // A change is first run as a preview, keyed as the Kernel keys that dry run (ToolCallRunner.DryRun): when the preview did
        // not succeed, the call ended there, with the preview's end and receipt (found by C26's test: a write to a file not in
        // the state it expects read as "not run").
        if (prepared.PreviewArgsCanonical is { } preview
            && Find(sessionId, turnId, request, id, prepared.Entry.Name, preview.Span) is { } dryRun
            && _ends.TryGetValue(dryRun, out (string Outcome, string? Detail) previewEnd)
            && !string.Equals(previewEnd.Outcome, CallOutcomes.Done, StringComparison.Ordinal))
        {
            return (new ConversationCallBody(id, name, summary, shown, previewEnd.Outcome, previewEnd.Detail, Operation: dryRun) { ElapsedMs = RanMs(dryRun), ErrorCode = CodeOf(previewEnd) }, _receipts.TryGetValue(dryRun, out Sha256Digest receipt) ? receipt : null);
        }

        return (new ConversationCallBody(id, name, summary, shown, turnEnded ? CallOutcomes.NotRun : CallOutcomes.Running), null);
    }

    /// <summary>The operation a call became, keyed as the Kernel keys it; null when it became none.</summary>
    private OperationId? Find(SessionId sessionId, TurnId turnId, int request, string id, string tool, ReadOnlySpan<byte> argsCanonical)
    {
        if (id.Length is 0 or > 256)
        {
            // The Kernel runs no call without a usable id.
            return null;
        }

        return FindExact(sessionId, turnId, ActionDigests.KeyedCallId(id, request), tool, argsCanonical)
            ?? FindExact(sessionId, turnId, id, tool, argsCanonical);
    }

    private OperationId? FindExact(SessionId sessionId, TurnId turnId, string id, string tool, ReadOnlySpan<byte> argsCanonical)
    {
        Sha256Digest args = ActionDigests.ComputeArgsDigest(tool, argsCanonical);
        return _byKey.TryGetValue(ActionDigests.ComputeIdempotencyKey(sessionId, turnId, id, args), out OperationId operation) ? operation : null;
    }

    private static JsonElement? Parse(string text)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text.Length == 0 ? "{}" : text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The argument that says most: a path, a command, a pattern, ... else the first text value.</summary>
    internal static string Summary(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        string? value = TellingArguments
            .Select(name => arguments.TryGetProperty(name, out JsonElement found) && found.ValueKind == JsonValueKind.String ? found.GetString() : null)
            .FirstOrDefault(static found => !string.IsNullOrEmpty(found))
            ?? arguments.EnumerateObject().Where(static property => property.Value.ValueKind == JsonValueKind.String).Select(static property => property.Value.GetString()).FirstOrDefault();
        value ??= string.Empty;
        return value.Length <= ConversationLimits.MaxSummaryLength ? value : value[..ConversationLimits.MaxSummaryLength];
    }
}
