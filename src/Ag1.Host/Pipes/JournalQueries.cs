using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Host.Events;
using Ag1.Journal;

namespace Ag1.Host.Pipes;

/// <summary>Bounded reads of the whole journal or a single session stream.</summary>
internal static class JournalQueries
{
    private const int MaxEventsPerRead = 1_024;

    private static async Task<JsonElement> ReadJournalAsync(JournalReader reader, EventHub hub, JournalReadBody read, CancellationToken cancellationToken)
    {
        IReadOnlyList<JournalEvent> events = await reader.ReadAsync(new Seq(Math.Max(1, read.FromSeq)), Math.Clamp(read.Max, 1, MaxEventsPerRead), cancellationToken).ConfigureAwait(false);
        return IpcBody.Encode(new JournalReadResultBody([.. events.Select(Subscription.ToBody)], hub.Head));
    }

    /// <summary>
    /// <c>session.events</c> (2026-12-10): a page of one session's events in stream order, read from its stream alone; refused for a
    /// session the journal does not have. It writes nothing.
    /// </summary>
    private static async Task<SessionEventsBody> ReadSessionEventsAsync(JournalReader reader, SessionEventsReadBody read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (read.AfterStreamSeq < 0 || read.Max is < 1 or > SessionEventsBody.MostEvents)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"A page of a session's events starts after position 0 or later and holds 1 to {SessionEventsBody.MostEvents} events.");
        }

        if (await reader.FindSessionAsync(read.SessionId, cancellationToken).ConfigureAwait(false) is null)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {read.SessionId} does not exist.");
        }

        IReadOnlyList<JournalEvent> events = await reader.ReadStreamAsync(StreamId.ForSession(read.SessionId), new StreamVersion(read.AfterStreamSeq), read.Max, cancellationToken).ConfigureAwait(false);
        return new SessionEventsBody([.. events.Select(Subscription.ToBody)], events.Count == read.Max);
    }

    /// <summary><c>journal.read</c>, or a session's own events (<c>session.events</c>).</summary>
    internal static async Task<JsonElement> ReadAsync(JournalReader reader, EventHub hub, string method, Envelope request, CancellationToken cancellationToken) => string.Equals(method, SessionMethods.Events, StringComparison.Ordinal)
        ? IpcBody.Encode(await ReadSessionEventsAsync(reader, IpcBody.Decode<SessionEventsReadBody>(request.Body), cancellationToken).ConfigureAwait(false))
        : await ReadJournalAsync(reader, hub, IpcBody.Decode<JournalReadBody>(request.Body), cancellationToken).ConfigureAwait(false);
}
