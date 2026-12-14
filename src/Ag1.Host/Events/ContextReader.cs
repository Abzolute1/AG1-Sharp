using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;
using Ag1.Kernel.Context.Working;

namespace Ag1.Host.Events;

/// <summary>
/// Answers <c>context.read</c> from the journal alone (context pass 2B): the session's stream is read for its compiles and rebases, and
/// folded into the view the context panel shows; the same fold the Host keeps up to date for <c>context.updated</c>, which it seeds.
/// </summary>
internal sealed class ContextReader(JournalReader reader, EventHub hub)
{
    private const int PageSize = 1_000;


    /// <summary>The models, for <c>context.mode.read</c> of a model; none for a Host composed without them.</summary>
    public Providers.ModelCatalog? Models { get; init; }

    /// <summary>
    /// <c>context.mode.read</c> (2026-12-03): the setting, and for a model the sentence of its most recent session that has sent a
    /// request and follows the model's setting, else under Auto where Auto starts its sessions and why.
    /// </summary>
    public async Task<ContextModeBody> ModeAsync(Sessions.WorkingSettings working, ContextModeReadBody read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(working);
        ContextModeBody body = working.Read(read);
        if (read is not { Profile: { } profileId, SessionId: null } || Models?.Find(profileId) is not { } profile)
        {
            return body;
        }

        IReadOnlyList<Domain.Ids.SessionId> sessions = Models.SessionsOf(profileId);
        IReadOnlyList<Journal.Rows.SessionRow> rows = sessions.Count == 0 ? [] : await reader.ListSessionsAsync(cancellationToken).ConfigureAwait(false);
        string? reason = await ModelMemoryReason.OfAsync(
            profile,
            body.Mode,
            rows.Where(row => sessions.Contains(row.SessionId)).Select(static row => (row.SessionId, row.LastSeq.Value)),
            session => !string.Equals(working.Read(new ContextModeReadBody(profileId, session)).From, Sessions.WorkingSettings.FromSession, StringComparison.Ordinal),
            (session, token) => ReadAsync(new ContextReadBody(session), token),
            cancellationToken).ConfigureAwait(false);
        return body with { Reason = reason };
    }

    /// <summary>What the session's last request held.</summary>
    /// <exception cref="Ag1Exception">The session does not exist.</exception>
    public async Task<ContextViewBody> ReadAsync(ContextReadBody read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (await reader.FindSessionAsync(read.SessionId, cancellationToken).ConfigureAwait(false) is null)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {read.SessionId} does not exist.");
        }

        var view = new ContextViewState();
        StreamId stream = StreamId.ForSession(read.SessionId);
        var version = StreamVersion.Empty;
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await reader.ReadStreamAsync(stream, version, PageSize, cancellationToken).ConfigureAwait(false);
            foreach (JournalEvent stored in page)
            {
                version = new StreamVersion(stored.StreamSeq);
                if (stored.Type is EventTypes.ContextCompiled or EventTypes.ContextRebased)
                {
                    view.Apply(EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span));
                }
            }

            if (page.Count < PageSize)
            {
                break;
            }
        }

        ContextViewBody body = view.Body(read.SessionId);
        hub.Adopt(read.SessionId, view);
        return body;
    }
}
