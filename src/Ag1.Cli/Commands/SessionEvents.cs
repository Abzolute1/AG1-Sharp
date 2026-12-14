using System.Text;
using Ag1.Cli.Hosting;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Cli.Commands;

/// <summary>
/// Every journal event of one session, in order (2026-12-10), for <c>ag1s session timeline</c> and <c>ag1s context explain</c>. An owner
/// connection reads the session's own stream through <c>session.events</c>; another role, which that method refuses, reads the whole
/// journal through <c>journal.read</c>, open to every client, and keeps the session's events: the same events, read more slowly.
/// </summary>
internal static class SessionEvents
{
    /// <summary>The most events one <c>journal.read</c> asks for.</summary>
    private const int JournalPage = 4_096;

    /// <summary>The session's events, oldest first; none when the journal has none of it.</summary>
    public static async Task<IReadOnlyList<JournalEventBody>> ReadAsync(HostLink link, SessionId session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(link);
        return link.IsOwner ? await OwnStreamAsync(link, session, cancellationToken).ConfigureAwait(false) : await WholeJournalAsync(link, StreamId.ForSession(session).ToString(), cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<JournalEventBody>> OwnStreamAsync(HostLink link, SessionId session, CancellationToken cancellationToken)
    {
        var events = new List<JournalEventBody>();
        long after = 0;
        while (true)
        {
            SessionEventsBody page;
            try
            {
                page = await link.CallAsync<SessionEventsReadBody, SessionEventsBody>(SessionMethods.Events, new SessionEventsReadBody(session, after), cancellationToken).ConfigureAwait(false);
            }
            catch (HostCallException missing) when (string.Equals(missing.Code, ErrorCodes.EntityNotFound.Value, StringComparison.Ordinal))
            {
                return [];
            }

            events.AddRange(page.Events);
            if (!page.More || page.Events.Count == 0)
            {
                return events;
            }

            after = page.Events[^1].StreamSeq;
        }
    }

    private static async Task<IReadOnlyList<JournalEventBody>> WholeJournalAsync(HostLink link, string stream, CancellationToken cancellationToken)
    {
        var events = new List<JournalEventBody>();
        long from = 1;
        while (true)
        {
            JournalReadResultBody read = await link.CallAsync<JournalReadBody, JournalReadResultBody>(UiMethods.JournalRead, new JournalReadBody(from, JournalPage), cancellationToken).ConfigureAwait(false);
            events.AddRange(read.Events.Where(one => string.Equals(one.Stream, stream, StringComparison.Ordinal)));
            if (read.Events.Count == 0 || read.Events[^1].Seq >= read.Head)
            {
                return events;
            }

            from = read.Events[^1].Seq + 1;
        }
    }

    /// <summary>An event as the registry decodes it for its type and schema version.</summary>
    /// <exception cref="System.Text.Json.JsonException">It is not a <typeparamref name="T"/>.</exception>
    public static T Read<T>(JournalEventBody one)
        where T : EventPayload
    {
        ArgumentNullException.ThrowIfNull(one);
        return EventRegistry.Decode(one.Type, one.SchemaVersion, Domain.Canonical.CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(one.Payload.GetRawText()))) as T
            ?? throw new System.Text.Json.JsonException($"The journal's event {one.Seq} of type {one.Type} is not a {typeof(T).Name}.");
    }
}
