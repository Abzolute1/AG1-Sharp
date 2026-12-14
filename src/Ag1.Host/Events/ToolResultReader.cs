using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;

namespace Ag1.Host.Events;

/// <summary>
/// Answers <c>conversation.result</c> (2026-12-03): one tool call's result, found as <c>conversation.read</c> finds its calls (linked to
/// their operations by <see cref="CallLinks"/>, with the catalog of the root the session's workspace was granted at), its receipt read
/// from the blob its operation's end names and decoded; then one page of the data the tool recorded. The Host words nothing a model reads
/// (AC-4.33), so a client is given the tool's own data, not the text the Kernel made of it. It writes nothing.
/// </summary>
internal sealed class ToolResultReader(JournalReader reader, IBlobStore blobs, IToolCatalog catalog)
{
    private const int PageSize = 1_024;

    /// <summary>A page of the call's result.</summary>
    /// <exception cref="MalformedValueException">The call id is empty or too long, or the offset is below 0.</exception>
    /// <exception cref="Ag1Exception">The session, or the call in it, does not exist.</exception>
    public async Task<CallResultBody> ReadAsync(CallResultReadBody read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (read.CallId is not { Length: > 0 and <= CallResultLimits.MaxCallIdLength } || read.Offset < 0)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"A call is named by its id, 1 to {CallResultLimits.MaxCallIdLength} characters, and a page starts at 0 or after.");
        }

        if (await reader.FindSessionAsync(read.SessionId, cancellationToken).ConfigureAwait(false) is not { } session)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {read.SessionId} does not exist.");
        }

        string? root = (await reader.FindWorkspaceGrantAsync(session.WorkspaceId, cancellationToken).ConfigureAwait(false))?.RootPath;
        IToolCatalog prepared = root is null ? catalog : catalog.ForWorkspace(root);
        (List<(TurnId Turn, TurnModelResponded Responded)> responses, HashSet<TurnId> ended, CallLinks links) = await StreamAsync(read.SessionId, cancellationToken).ConfigureAwait(false);
        for (int index = responses.Count - 1; index >= 0; index--)
        {
            (TurnId turn, TurnModelResponded responded) = responses[index];
            if ((read.TurnId is { } wanted && wanted != turn) || (read.Request is { } request && request != responded.Request))
            {
                continue;
            }

            IReadOnlyList<ModelEvent> events = ModelCodec.DecodeEvents(await BlobAsync(responded.Response, cancellationToken).ConfigureAwait(false));
            if (!events.OfType<ToolCallStart>().Any(start => string.Equals(start.Id, read.CallId, StringComparison.Ordinal)))
            {
                continue;
            }

            (ConversationCallBody call, Sha256Digest? receipt) = (await links.CallsAsync(read.SessionId, turn, responded.Request, ended.Contains(turn), events, prepared, blobs, cancellationToken).ConfigureAwait(false))
                .Last(found => string.Equals(found.Call.Id, read.CallId, StringComparison.Ordinal));
            ToolReceipt? recorded = receipt is { } digest ? ToolReceiptCodec.Decode(await BlobAsync(digest, cancellationToken).ConfigureAwait(false)) : null;
            CallResultBody page = Page(read, turn, responded.Request, call, recorded?.Data.GetRawText() ?? string.Empty);
            return recorded?.Error is { } error ? page with { Detail = error.Message } : page;
        }

        throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {read.SessionId} has no tool call '{read.CallId}'{(read.TurnId is { } named ? $" in turn {named}" : string.Empty)}.");
    }

    /// <summary>The page of <paramref name="text"/> the request starts at, never splitting a character's two halves.</summary>
    internal static CallResultBody Page(CallResultReadBody read, TurnId turn, int request, ConversationCallBody call, string text)
    {
        int start = Math.Min(read.Offset, text.Length);
        if (start > 0 && start < text.Length && char.IsLowSurrogate(text[start]))
        {
            start--;
        }

        int end = Math.Min(text.Length, start + CallResultLimits.PageChars);
        if (end < text.Length && end > start && char.IsHighSurrogate(text[end - 1]))
        {
            end--;
        }

        bool failed = string.Equals(call.Outcome, CallOutcomes.Failed, StringComparison.Ordinal);
        return new CallResultBody(read.SessionId, turn, request, call.Id, call.Name, call.Outcome, text[start..end], start, text.Length, end < text.Length ? end : null, call.Detail, failed ? true : null);
    }

    private async Task<(List<(TurnId, TurnModelResponded)> Responses, HashSet<TurnId> Ended, CallLinks Links)> StreamAsync(SessionId sessionId, CancellationToken cancellationToken)
    {
        var responses = new List<(TurnId, TurnModelResponded)>();
        var ended = new HashSet<TurnId>();
        var links = new CallLinks();
        StreamVersion after = StreamVersion.Empty;
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await reader.ReadStreamAsync(StreamId.ForSession(sessionId), after, PageSize, cancellationToken).ConfigureAwait(false);
            foreach (JournalEvent stored in page)
            {
                after = new StreamVersion(stored.StreamSeq);
                EventPayload payload = EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span);
                links.Collect(payload, stored.OccurredUtc);
                switch (payload)
                {
                    case TurnModelResponded responded:
                        responses.Add((responded.TurnId, responded));
                        break;
                    case TurnEnded turnEnded:
                        ended.Add(turnEnded.TurnId);
                        break;
                }
            }

            if (page.Count < PageSize)
            {
                return (responses, ended, links);
            }
        }
    }

    private async Task<byte[]> BlobAsync(Sha256Digest digest, CancellationToken cancellationToken)
    {
        Stream content = await blobs.OpenReadAsync(digest, cancellationToken).ConfigureAwait(false);
        await using (content.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            return buffer.ToArray();
        }
    }
}
