using System.Collections.Concurrent;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;
using Ag1.Journal.Rows;

namespace Ag1.Host.Events;

/// <summary>
/// What <c>session.list</c> says of a session beyond its row (plan revision 89, design notes C34): its
/// title and the time of its last event. The title is its first goal's objective, else its first prompt's first line, cut
/// at 80 characters; none before its first turn. A title once found is kept, since neither ever changes. Every session is read
/// in one query of the journal, which finds the events the title comes from by type on the stream's index and the time from
/// the session's last sequence number (audit 2026-12-02, J7); only a title that comes from a prompt reads that prompt's blob,
/// once for the Host's life.
/// </summary>
internal sealed class SessionFacts(JournalReader reader, IBlobStore blobs)
{
    /// <summary>The longest title, in characters.</summary>
    public const int MaxTitle = 80;

    private static readonly string[] TitleTypes = [EventTypes.GoalStarted, EventTypes.TurnStarted, EventTypes.SessionImageCreated];

    private static readonly string[] OfferTypes = [EventTypes.OfferMade, EventTypes.OfferAnswered];

    /// <summary>How many offer events one read of a session's stream takes.</summary>
    private const int OfferPage = 256;

    private readonly ConcurrentDictionary<SessionId, string> _titles = new();

    // Each session's open offer as last read, by the time of its last event then, so the journal is read again only when it moved on.
    private readonly ConcurrentDictionary<SessionId, (DateTimeOffset? At, OfferMade? Open)> _offers = new();

    /// <summary>The session's title, or null before its first turn; and when its last event happened, or null with none.</summary>
    public async Task<(string? Title, DateTimeOffset? LastActivityUtc)> ReadAsync(SessionId sessionId, CancellationToken cancellationToken)
    {
        DateTimeOffset? last = null;
        if (await reader.FindSessionAsync(sessionId, cancellationToken).ConfigureAwait(false) is { } row
            && await reader.ReadAsync(row.LastSeq, 1, cancellationToken).ConfigureAwait(false) is [{ } latest])
        {
            last = latest.OccurredUtc;
        }

        if (_titles.TryGetValue(sessionId, out string? known))
        {
            return (known, last);
        }

        GoalStarted? goal = null;
        Sha256Digest? prompt = null;
        IReadOnlyList<JournalEvent> first = await reader.ReadStreamOfTypesAsync(StreamId.ForSession(sessionId), TitleTypes, StreamVersion.Empty, SessionListRow.TitleWindow, cancellationToken).ConfigureAwait(false);
        foreach (JournalEvent stored in first.Where(static stored => stored.StreamSeq <= SessionListRow.TitleWindow))
        {
            switch (EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span))
            {
                case GoalStarted started:
                    goal ??= started;
                    break;
                case TurnStarted started:
                    prompt ??= started.Prompt;
                    break;
                case SessionImageCreated image:
                    prompt ??= image.Prompt;
                    break;
            }
        }

        return (await TitleAsync(sessionId, goal, prompt, cancellationToken).ConfigureAwait(false), last);
    }

    /// <summary>Every session as <c>session.list</c> shows it; <paramref name="asking"/> says whether one has a question open.</summary>
    public Task<List<SessionInfoBody>> ListAsync(Func<SessionId, bool> asking, CancellationToken cancellationToken) =>
        ListAsync(new SessionListView(asking, static _ => false, static _ => new Sessions.SessionLabel(), IncludeArchived: false), cancellationToken);

    /// <summary>
    /// Every session as <c>session.list</c> shows it with the owner's labels (desktop of 2026-12-03): a deleted one never, an archived
    /// one only when <paramref name="view"/> asks for those, and a title of the owner's own in place of the one the first prompt gives.
    /// </summary>
    public async Task<List<SessionInfoBody>> ListAsync(SessionListView view, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(view);
        IReadOnlyList<SessionListRow> rows = await reader.ListSessionSummariesAsync(cancellationToken).ConfigureAwait(false);
        var listed = new List<SessionInfoBody>(rows.Count);

        // Each folder's repository is read once a listing, so a branch switched since the last one shows at once.
        var heads = new Dictionary<WorkspaceId, (bool Repository, string? Branch)>();
        foreach (SessionListRow row in rows)
        {
            Sessions.SessionLabel label = view.Labels(row.SessionId);
            if ((label.DeletedUtc is not null && !view.IncludeDeleted) || (label.Archived && !view.IncludeArchived))
            {
                continue;
            }

            // A question waiting for an owner (plan revision 83, C28) says more than that the turn runs.
            bool asking = view.Asking(row.SessionId);
            SessionSettingsBody? settings = view.Agents?.Invoke(row.SessionId);
            bool busy = row.TurnOpen || view.Busy(row.SessionId);
            string run = asking ? SessionRunStates.NeedsApproval : Pipes.RequestRouter.RunState(row.TurnOpen, row.TurnOpen ? null : row.GoalPhase, row.GoalPaused, row.GoalAtLimit);
            string? title = label.Title ?? await TitleAsync(row.SessionId, row.FirstGoal, row.OpeningImage?.Prompt ?? row.FirstTurn?.Prompt, cancellationToken).ConfigureAwait(false);
            (bool repository, string? branch) = view.Folders?.GetValueOrDefault(row.WorkspaceId) is { } folder
                ? heads.TryGetValue(row.WorkspaceId, out (bool, string?) known) ? known : heads[row.WorkspaceId] = Sessions.GitHead.Read(folder)
                : (false, null);
            (string Kind, string For)? waiting = view.Asked is null ? null : await WaitingAsync(row, view.Asked, cancellationToken).ConfigureAwait(false);
            listed.Add(new SessionInfoBody(row.SessionId, row.WorkspaceId, UiMessages.StateName(row.State), row.Tainted, row.Mode is { } own ? UiMessages.ModeName(own) : null, run, title, row.LastActivityUtc)
            {
                Pinned = label.Pinned ? true : null,
                Archived = label.Archived ? true : null,
                Busy = busy ? true : null,
                Asking = asking ? true : null,
                Renamed = label.Title is null ? null : true,
                Agents = settings?.Agents,
                AgentsRunning = settings?.Running,
                Ultra = settings?.Ultra,
                Repository = repository ? true : null,
                Branch = branch,
                Goal = row.LatestGoalPhase is { } phase ? GoalReader.Camel(phase.ToString()) : null,
                Waiting = waiting?.Kind,
                WaitingFor = waiting is { } what ? WaitingLine(what.For) : null,
            });
        }

        return listed;
    }

    /// <summary>
    /// What of the session waits for the owner's answer (2026-12-11): the plan or approval its presenter holds open, else the offer the
    /// journal holds open, the harness's offer to plan first or the model's decision card; null when nothing waits.
    /// </summary>
    private async Task<(string Kind, string For)?> WaitingAsync(SessionListRow row, Func<SessionId, (string Kind, string For)?> asked, CancellationToken cancellationToken)
    {
        if (asked(row.SessionId) is { } question)
        {
            return question;
        }

        // A closed session's card waits too: a run that ends closes its session, and 'ag1s session send' answers the card it left.
        OfferMade? open = await OpenOfferAsync(row, cancellationToken).ConfigureAwait(false);
        return open is null ? null
            : open.Origin is null ? (SessionWaiting.Decision, open.Question)
            : open.Goal is not null ? (SessionWaiting.PlanOffer, open.Question)
            : null; // A harness offer recorded without its goal starts nothing: it reads as expired.
    }

    /// <summary>The session's offer no answer has followed, as <c>OfferRecord</c> keeps it; read again only once the session has moved on.</summary>
    private async Task<OfferMade?> OpenOfferAsync(SessionListRow row, CancellationToken cancellationToken)
    {
        if (_offers.TryGetValue(row.SessionId, out (DateTimeOffset? At, OfferMade? Open) known) && known.At == row.LastActivityUtc)
        {
            return known.Open;
        }

        OfferMade? open = null;
        StreamVersion after = StreamVersion.Empty;
        while (true)
        {
            IReadOnlyList<JournalEvent> read = await reader.ReadStreamOfTypesAsync(StreamId.ForSession(row.SessionId), OfferTypes, after, OfferPage, cancellationToken).ConfigureAwait(false);
            foreach (JournalEvent stored in read)
            {
                open = EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span) switch
                {
                    OfferMade made => made,
                    OfferAnswered answered when open is { } waiting && waiting.TurnId == answered.OfferTurnId => null,
                    _ => open,
                };
                after = new StreamVersion(stored.StreamSeq);
            }

            if (read.Count < OfferPage)
            {
                break;
            }
        }

        _offers[row.SessionId] = (row.LastActivityUtc, open);
        return open;
    }

    /// <summary>A waiting thing's line, made one line and cut at <see cref="MaxTitle"/> characters like a title.</summary>
    internal static string WaitingLine(string text) => TitleOf(text.ReplaceLineEndings(" ")) ?? string.Empty;

    /// <summary>A title from <paramref name="text"/>: its first line that holds anything, trimmed and cut at <see cref="MaxTitle"/>.</summary>
    public static string? TitleOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string? line = text.Split('\n').Select(static part => part.Trim()).FirstOrDefault(static part => part.Length > 0);
        return line is null ? null : line.Length <= MaxTitle ? line : line[..(MaxTitle - 1)].TrimEnd() + "…";
    }

    /// <summary>The kept title, else the first goal's objective, else the first prompt's first line, which is then kept.</summary>
    private async Task<string?> TitleAsync(SessionId sessionId, GoalStarted? goal, Sha256Digest? prompt, CancellationToken cancellationToken)
    {
        if (_titles.TryGetValue(sessionId, out string? known))
        {
            return known;
        }

        string? found = goal is not null ? TitleOf(goal.Objective) : prompt is { } digest ? await PromptTitleAsync(digest, cancellationToken).ConfigureAwait(false) : null;
        return found is null ? null : _titles.GetOrAdd(sessionId, found);
    }

    private async Task<string?> PromptTitleAsync(Sha256Digest digest, CancellationToken cancellationToken)
    {
        try
        {
            Stream content = await blobs.OpenReadAsync(digest, cancellationToken).ConfigureAwait(false);
            await using (content.ConfigureAwait(false))
            {
                using var text = new StreamReader(content, Encoding.UTF8);
                char[] buffer = new char[1024];
                int read = await text.ReadBlockAsync(buffer, cancellationToken).ConfigureAwait(false);
                return TitleOf(new string(buffer, 0, read));
            }
        }
        catch (Exception unreadable) when (unreadable is IOException or InvalidOperationException or Ag1.Domain.Errors.Ag1Exception)
        {
            return null;
        }
    }
}
