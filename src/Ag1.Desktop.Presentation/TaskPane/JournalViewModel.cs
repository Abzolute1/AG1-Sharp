using System.Collections.ObjectModel;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// The Context and History tabs (plan revision 79, design notes C24): the session's stream read with
/// <c>journal.read</c> as the CLI's <c>context explain</c> reads it, the first time a tab asks, then kept by appending the
/// subscription's <c>journal.event</c>s; after <c>resync</c> it is read again. Each row is one recorded event's values.
/// </summary>
public sealed partial class JournalViewModel : ObservableObject
{
    /// <summary>The most requests the Context tab shows (AC-6.12).</summary>
    public const int MaxRequests = 50;

    /// <summary>The most events the History tab shows.</summary>
    public const int MaxEvents = 500;

    private const int Page = 4_096;

    private readonly HostConnection _connection;
    private readonly IUiDispatcher _ui;
    private readonly string _stream;
    private readonly Lock _gate = new();
    private readonly List<JournalEventBody> _held = [];
    private readonly Dictionary<(TurnId, int), int> _cached = [];
    private readonly Dictionary<(TurnId, int), string> _rebases = [];
    private readonly List<ContextCompiled> _compiled = [];
    private long _lastSeq = -1;
    private bool _loading;
    private bool _loaded;

    public JournalViewModel(HostConnection connection, IUiDispatcher ui, SessionId sessionId)
    {
        _connection = connection;
        _ui = ui;
        _stream = StreamId.ForSession(sessionId).ToString();
    }

    /// <summary>The last requests, oldest first.</summary>
    public ObservableCollection<ContextRow> Requests { get; } = [];

    /// <summary>The last events, oldest first.</summary>
    public ObservableCollection<HistoryRow> Events { get; } = [];

    /// <summary>Verification receipts, artifacts and leases, oldest first (C25).</summary>
    public ObservableCollection<RecordRow> Evidence { get; } = [];

    /// <summary>Episodes, oldest first (C25).</summary>
    public ObservableCollection<RecordRow> Episodes { get; } = [];

    /// <summary>Plans submitted for the goal, oldest first (C25).</summary>
    public ObservableCollection<RecordRow> Plans { get; } = [];

    /// <summary>Whether the stream is being read.</summary>
    [ObservableProperty]
    public partial bool IsReading { get; private set; }

    /// <summary>Why the stream could not be read; empty when it was.</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = string.Empty;

    /// <summary>Whether the stream could not be read.</summary>
    public bool HasProblem => Problem.Length > 0;

    /// <summary>Whether the Context tab has nothing to show.</summary>
    public bool HasNoRequests => _loaded && Requests.Count == 0;

    /// <summary>Whether the Evidence tab has nothing to show.</summary>
    public bool HasNoEvidence => _loaded && Evidence.Count == 0;

    /// <summary>Whether the Episodes tab has nothing to show.</summary>
    public bool HasNoEpisodes => _loaded && Episodes.Count == 0;

    /// <summary>Whether the Plans tab has nothing to show.</summary>
    public bool HasNoPlans => _loaded && Plans.Count == 0;

    /// <summary>Reads the stream the first time a tab asks; later calls do nothing.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_loading || _loaded)
            {
                return;
            }

            _loading = true;
        }

        await ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>One event of the subscription; called on the connection's reading thread.</summary>
    public void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.Equals(envelope.Method, UiMethods.Resync, StringComparison.Ordinal))
        {
            bool again;
            lock (_gate)
            {
                again = _loaded;
                _loaded = false;
                _loading = again;
                _held.Clear();
            }

            if (again)
            {
                _ = ReadAsync(CancellationToken.None);
            }

            return;
        }

        if (!string.Equals(envelope.Method, UiMethods.JournalEvent, StringComparison.Ordinal) || IpcBody.Decode<JournalEventBody>(envelope.Body) is not { } stored || !string.Equals(stored.Stream, _stream, StringComparison.Ordinal))
        {
            return;
        }

        lock (_gate)
        {
            if (_loading)
            {
                _held.Add(stored);
                return;
            }

            if (!_loaded)
            {
                return;
            }
        }

        _ui.Post(() => Take([stored]));
    }

    /// <summary>A journal event's type in words: <c>turn.model_requested</c> reads "Turn model requested".</summary>
    internal static string TypeWords(string type)
    {
        string words = type.Replace('.', ' ').Replace('_', ' ');
        return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>Why a request was a rebase, in words.</summary>
    internal static string ReasonWords(RebaseReason reason) => reason switch
    {
        RebaseReason.Pressure => "pressure",
        RebaseReason.ConfigurationChanged => "configuration changed",
        RebaseReason.Resumed => "resumed",
        _ => reason.ToString(),
    };

    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        _ui.Post(() =>
        {
            IsReading = true;
            Problem = string.Empty;
            OnPropertyChanged(nameof(HasProblem));
        });
        var events = new List<JournalEventBody>();
        try
        {
            for (long from = 0; ;)
            {
                JournalReadResultBody read = await _connection.CallAsync<JournalReadBody, JournalReadResultBody>(UiMethods.JournalRead, new JournalReadBody(from, Page), cancellationToken).ConfigureAwait(false);
                events.AddRange(read.Events.Where(one => string.Equals(one.Stream, _stream, StringComparison.Ordinal)));
                if (read.Events.Count < Page)
                {
                    break;
                }

                from = read.Events[^1].Seq + 1;
            }
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            _ui.Post(() =>
            {
                IsReading = false;
                Problem = "The background service could not read this session's journal: " + failed.Message;
                OnPropertyChanged(nameof(HasProblem));
            });
            lock (_gate)
            {
                _loading = false;
            }

            return;
        }

        List<JournalEventBody> held;
        lock (_gate)
        {
            held = [.. _held];
            _held.Clear();
            _loading = false;
            _loaded = true;
        }

        _ui.Post(() =>
        {
            Clear();
            Take([.. events, .. held]);
            IsReading = false;
            Changed();
        });
    }

    private void Clear()
    {
        _lastSeq = -1;
        _cached.Clear();
        _rebases.Clear();
        _compiled.Clear();
        Requests.Clear();
        Events.Clear();
        Evidence.Clear();
        Episodes.Clear();
        Plans.Clear();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(HasNoRequests));
        OnPropertyChanged(nameof(HasNoEvidence));
        OnPropertyChanged(nameof(HasNoEpisodes));
        OnPropertyChanged(nameof(HasNoPlans));
    }

    /// <summary>Adds events not yet shown, in sequence order; on the UI thread.</summary>
    private void Take(IEnumerable<JournalEventBody> events)
    {
        bool requests = false;
        foreach (JournalEventBody stored in events.OrderBy(static one => one.Seq))
        {
            if (stored.Seq <= _lastSeq)
            {
                continue;
            }

            _lastSeq = stored.Seq;
            Events.Add(new HistoryRow(stored.Seq, stored.OccurredUtc, TypeWords(stored.Type)));
            if (Events.Count > MaxEvents)
            {
                Events.RemoveAt(0);
            }

            requests |= Note(stored);
            Record(stored);
        }

        Changed();

        if (requests)
        {
            Requests.Clear();
            foreach (ContextCompiled compiled in _compiled.TakeLast(MaxRequests))
            {
                (TurnId, int) key = (compiled.TurnId, compiled.Request);
                Requests.Add(ContextRow.Of(compiled, _cached.TryGetValue(key, out int cached) ? cached : null, _rebases.GetValueOrDefault(key)));
            }

            OnPropertyChanged(nameof(HasNoRequests));
        }
    }

    /// <summary>Adds or settles the Evidence, Episodes or Plans row of one event (C25).</summary>
    private void Record(JournalEventBody stored)
    {
        if (stored.Type is not (EventTypes.VerifyRecorded or EventTypes.ArtifactRecorded or EventTypes.LeaseGranted or EventTypes.LeaseReleased
            or EventTypes.EpisodeOpened or EventTypes.EpisodeClosed or EventTypes.GoalPlanSubmitted or EventTypes.PlanAccepted or EventTypes.PlanRejected))
        {
            return;
        }

        DateTimeOffset at = stored.OccurredUtc;
        switch (EventRegistry.Decode(stored.Type, stored.SchemaVersion, Encoding.UTF8.GetBytes(stored.Payload.GetRawText())))
        {
            case VerificationRecorded receipt:
                Evidence.Add(RecordRow.Of(receipt, at));
                break;
            case ArtifactRecorded artifact:
                Evidence.Add(RecordRow.Of(artifact, at));
                break;
            case LeaseGranted lease:
                Evidence.Add(RecordRow.Of(lease, at));
                break;
            case LeaseReleased released:
                Settle(Evidence, "lease " + TypedId.Format(released.ArtifactId), row => row with { Heading = "Lease released", Detail = row.Detail + "; released: " + RecordRow.Words(released.Reason.ToString()) });
                break;
            case EpisodeOpened opened:
                Episodes.Add(RecordRow.Of(opened, at));
                break;
            case EpisodeClosed closed:
                Settle(Episodes, TypedId.Format(closed.EpisodeId), row => row with
                {
                    Heading = "Episode " + RecordRow.Words(closed.Outcome.ToString()),
                    Detail = closed.Claims.Count == 0 ? "no claims" : string.Join("; ", closed.Claims.Take(5).Select(static claim => RecordRow.Words(claim.Kind.ToString()) + ": " + claim.Statement)) + (closed.Claims.Count > 5 ? "; …" : string.Empty),
                });
                break;
            case GoalPlanSubmitted plan:
                Plans.Add(RecordRow.Of(plan, at));
                break;
            case PlanAccepted accepted:
                Settle(Plans, TypedId.Format(accepted.PlanId), static row => row with { Heading = "Plan accepted", Detail = string.Empty });
                break;
            case PlanRejected rejected:
                Settle(Plans, TypedId.Format(rejected.PlanId), row => row with { Heading = "Plan rejected", Detail = rejected.Reason ?? string.Empty });
                break;
        }
    }

    /// <summary>Replaces the row of <paramref name="key"/> with what the settling event says of it; nothing when it is not shown.</summary>
    private static void Settle(ObservableCollection<RecordRow> rows, string key, Func<RecordRow, RecordRow> settled)
    {
        for (int index = rows.Count - 1; index >= 0; index--)
        {
            if (string.Equals(rows[index].Key, key, StringComparison.Ordinal))
            {
                rows[index] = settled(rows[index]);
                return;
            }
        }
    }

    /// <summary>Keeps what the Context tab needs of one event; true when its rows change.</summary>
    private bool Note(JournalEventBody stored)
    {
        if (stored.Type is not (EventTypes.ContextCompiled or EventTypes.ContextRebased or EventTypes.TurnModelResponded))
        {
            return false;
        }

        EventPayload payload = EventRegistry.Decode(stored.Type, stored.SchemaVersion, Encoding.UTF8.GetBytes(stored.Payload.GetRawText()));
        switch (payload)
        {
            case ContextCompiled compiled:
                _compiled.Add(compiled);
                break;
            case ContextRebased rebased:
                _rebases[(rebased.TurnId, rebased.Request)] = ReasonWords(rebased.Reason);
                break;
            case TurnModelResponded { CachedInputTokens: { } cached } responded:
                _cached[(responded.TurnId, responded.Request)] = cached;
                break;
        }

        return true;
    }
}
