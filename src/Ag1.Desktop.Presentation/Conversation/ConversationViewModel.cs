using System.Collections.ObjectModel;
using System.Threading.Channels;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The conversation of one session (P6.4 contract 3; plan revision 73, C13; v11 stage B). What it shows is the Host's: the turns
/// of <c>conversation.read</c>, and while a turn is open its <c>turn.text</c>, <c>turn.thinking</c>, <c>turn.rate</c> and
/// <c>turn.tool</c> events, which the Host's words take over in place. <see cref="Transcript"/> holds what the view shows;
/// <see cref="Turns"/> holds the Host's words of each turn, for what else reads them. A tool event has the open turn read
/// again, one turn only, so its rows become the Host's within moments; a turn's start and end, and a resync, read the
/// conversation again. A read the Host refuses says so at the transcript's end, and the next change reads again (D18).
/// </summary>
public sealed partial class ConversationViewModel : ObservableObject, IAsyncDisposable
{
    private readonly HostConnection _connection;
    private readonly IUiDispatcher _ui;
    private readonly SessionId _sessionId;
    private readonly string _stream;
    private readonly CancellationTokenSource _life = new();
    private readonly Channel<bool> _rereads = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly Task _rereading;
    private readonly StreamBatch _batch;
    private int _sending;
    private int _wantAll;
    private int _wantOpen;

    /// <summary>The conversation of <paramref name="sessionId"/>, read through <paramref name="connection"/>.</summary>
    public ConversationViewModel(HostConnection connection, IUiDispatcher ui, string sessionId, TimeProvider? time = null)
    {
        _connection = connection;
        _ui = ui;
        _sessionId = Ag1.Domain.Ids.SessionId.Parse(sessionId);
        _stream = StreamId.ForSession(_sessionId).ToString();
        SessionId = sessionId;
        Speed = new DecodeSpeed(time ?? TimeProvider.System);
        Transcript = new TranscriptViewModel(time ?? TimeProvider.System) { Results = new CallResults(connection, ui, _sessionId) { Sites = SiteMarks.Over(connection, ui) } };
        _batch = new StreamBatch(ui, Transcript.Text, Transcript.Thinking);
        Offers.Send = (text, pick) => SendAsync(text, offer: pick);
        _rereading = RereadLoopAsync(_life.Token);
    }

    /// <summary>The decision cards: which shows its buttons, and the press of one (2026-12-10).</summary>
    public OfferCards Offers { get; } = new();

    /// <summary>The session's id, as the Host formats it.</summary>
    public string SessionId { get; }

    /// <summary>What the view shows: every turn's blocks, changed in place.</summary>
    public TranscriptViewModel Transcript { get; }

    /// <summary>The live decode speed of its running turn on a server that reports its counters (D-P8-114), shown above the composer.</summary>
    public DecodeSpeed Speed { get; }

    /// <summary>The Host's words of the turns read so far, oldest first.</summary>
    public ObservableCollection<TurnItem> Turns { get; } = [];

    /// <summary>Whether the Host has turns earlier than those read.</summary>
    [ObservableProperty]
    public partial bool HasEarlier { get; private set; }

    /// <summary>Whether a prompt this window sent is running.</summary>
    [ObservableProperty]
    public partial bool IsSending { get; private set; }

    /// <summary>
    /// Whether a turn of the session runs: one this window sent, or one the Host reports open (sent before the window closed, or by
    /// another client). Stop and the queue follow it.
    /// </summary>
    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    /// <summary>The follow-ups queued while a turn runs, sent in order as each turn ends.</summary>
    public FollowUps Queue { get; } = new();

    /// <summary>The files attached to the message being written, sent with it.</summary>
    public Attachments Attachments { get; } = new();

    /// <summary>What the Host answered to a message sent that the turns do not show: a refusal, or how the turn ended.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    /// <summary>Reads the session's latest turns.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            ConversationBody read = await ReadAsync(beforeSeq: null, ConversationLimits.MaxTurns, cancellationToken).ConfigureAwait(false);
            _batch.Then(() =>
            {
                HasEarlier = read.More;
                Merge(read);
                IsRead = true;
            });
        }
        catch (HostCallException refused)
        {
            _batch.Then(() => Transcript.Notice(HostRefusals.Words(refused, "This conversation could not be read.")));
        }
    }

    /// <summary>Whether its first read came back: until then an empty transcript is still loading, not a new session.</summary>
    [ObservableProperty]
    public partial bool IsRead { get; private set; }

    /// <summary>Reads the turns before the earliest one shown.</summary>
    public async Task LoadEarlierAsync(CancellationToken cancellationToken)
    {
        long? before = Turns.Count == 0 ? null : Turns[0].Seq;
        try
        {
            ConversationBody read = await ReadAsync(before, ConversationLimits.MaxTurns, cancellationToken).ConfigureAwait(false);
            _batch.Then(() =>
            {
                HasEarlier = read.More;
                Merge(read);
            });
        }
        catch (HostCallException refused)
        {
            _batch.Then(() => Transcript.Notice(HostRefusals.Words(refused, "The earlier messages could not be read.")));
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException)
        {
            // The connection ended; the shell shows it.
        }
    }

    /// <summary>
    /// Sends <paramref name="prompt"/> as a turn of the session and waits for it to end; while a turn runs, it is queued instead and
    /// sent when that turn ends. The turn belongs to the session, not to this window (P7): closing the window or opening another
    /// session never cancels it; Stop does, through <c>turn.stop</c>. With <paramref name="planFirst"/> it starts a goal in
    /// plan-first mode instead, its objective the message (C33); with <paramref name="goal"/> a goal that works at once, with its criteria
    /// and budgets (row D-P8-87). <paramref name="attachments"/> go with a message as <c>prompt.send</c> names them; a goal takes none.
    /// <paramref name="offer"/> is the reply of a decision card pressed to send it (2026-12-10); any message takes the cards' buttons away.
    /// False when the Host did not take the message (refused, or the connection ended under it before its turn was seen), so that its
    /// words can be given back. A message, not a plan or goal, shows at once as the owner's bubble (<see cref="Pend"/>) until its turn does.
    /// </summary>
    public async Task<bool> SendAsync(string prompt, bool planFirst = false, IReadOnlyList<string>? attachments = null, Goals.GoalRequest? goal = null, PromptOfferBody? offer = null)
    {
        string text = prompt?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return true;
        }

        if (IsRunning || Interlocked.CompareExchange(ref _sending, 1, 0) != 0)
        {
            _ui.Post(() =>
            {
                Transcript.Pending.Withdraw(text);
                Queue.Add(text, planFirst, attachments, goal);
            });
            return true;
        }

        // Whether the Host took it is known from its turn once seen (connection ended) or its refusal; nothing of a message before counts.
        bool pends = !planFirst && goal is null;
        Transcript.Pending.Leaves();
        _ui.Post(() =>
        {
            IsSending = true;
            IsRunning = true;
            Notice = null;
            Offers.Close();
            _ = !pends || Transcript.Pending.Show(text);
        });
        string? notice;
        bool taken = true;
        try
        {
            // With Plan chosen under the input (C33), the message starts a goal in plan-first mode: the model investigates,
            // and its plan waits for the owner's approval.
            TurnResultBody result = planFirst || goal is not null
                ? await _connection.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, goal?.Body(_sessionId, text) ?? new GoalStartBody(_sessionId, text, Mode: GoalModes.PlanFirst), CancellationToken.None).ConfigureAwait(false)
                : await _connection.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(_sessionId, text, attachments, offer), CancellationToken.None).ConfigureAwait(false);
            notice = TurnNotices.Of(result);
        }
        catch (HostCallException refused)
        {
            taken = pends && Transcript.Pending.Taken;
            // In plain words with what to do, never the service's ids, codes or state names (2026-12-03).
            notice = HostRefusals.Words(refused, planFirst ? "The plan was not started." : goal is not null ? "The goal was not started." : "Your message was not sent.");
        }
        catch (Exception ended) when (ended is OperationCanceledException or IOException or ObjectDisposedException)
        {
            taken = pends && Transcript.Pending.Taken;
            notice = _life.IsCancellationRequested ? null : "The connection to the background service ended before the turn did.";
        }
        finally
        {
            Interlocked.Exchange(ref _sending, 0);
        }

        if (_life.IsCancellationRequested)
        {
            return taken;
        }

        _ui.Post(() =>
        {
            IsSending = false;
            Notice = notice;
            _ = taken || Transcript.Pending.Withdraw(text);
        });
        Reread(all: true);
        return taken;
    }

    /// <summary>
    /// Shows <paramref name="prompt"/> at once as the owner's bubble, before anything is asked of the Host or the model (the owner,
    /// 2026-12-13); on the UI thread. False when it would be queued behind a running turn, which shows it in the queue instead.
    /// </summary>
    public bool Pend(string prompt) => !IsRunning && Volatile.Read(ref _sending) == 0 && prompt?.Trim() is { Length: > 0 } text && Transcript.Pending.Show(text);

    /// <summary>
    /// Asks the Host to stop the session's running turn through <c>turn.stop</c>, whoever sent it; it ends as cancelled. What is queued
    /// stays queued, and is sent once the turn has ended.
    /// </summary>
    public async Task StopAsync()
    {
        try
        {
            TurnStopResultBody stopped = await _connection.CallAsync<SessionRefBody, TurnStopResultBody>(UiMethods.TurnStop, new SessionRefBody(_sessionId), _life.Token).ConfigureAwait(false);
            if (!stopped.Stopped)
            {
                Reread(all: true);
            }
        }
        catch (HostCallException refused)
        {
            _ui.Post(() => Notice = HostRefusals.Words(refused, "The reply was not stopped."));
        }
        catch (Exception ended) when (ended is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The window closed or the connection ended; the shell shows which.
        }
    }

    /// <summary>One event of the connection's subscription; called on the connection's reading thread.</summary>
    public void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        switch (envelope.Method)
        {
            case UiMethods.TurnText when IpcBody.Decode<TurnTextBody>(envelope.Body) is { } text && text.SessionId == _sessionId:
                _batch.Text(TypedId.Format(text.TurnId), text.Text);
                break;
            case UiMethods.TurnThinking when IpcBody.Decode<TurnTextBody>(envelope.Body) is { } thought && thought.SessionId == _sessionId:
                _batch.Thinking(TypedId.Format(thought.TurnId), thought.Text);
                break;
            case UiMethods.TurnRetry when IpcBody.Decode<TurnRetryBody>(envelope.Body) is { } retry && retry.SessionId == _sessionId:
                // Audit P13: a minimal hook, for the transcript's rebuild to take over: the answer streamed so far is withdrawn.
                _batch.Then(() =>
                {
                    Speed.Restart();
                    Transcript.Withdraw(TypedId.Format(retry.TurnId));
                });
                break;
            case AgentMethods.TurnUltra when IpcBody.Decode<TurnUltraBody>(envelope.Body) is { } ultra && ultra.SessionId == _sessionId:
                _batch.Then(() => Transcript.Ultra(TypedId.Format(ultra.TurnId), ultra.Text));
                break;
            case UiMethods.TurnRate when IpcBody.Decode<TurnRateBody>(envelope.Body) is { } rate && rate.SessionId == _sessionId:
                _batch.Then(() => Rate(rate));
                break;
            case UiMethods.TurnActivity when IpcBody.Decode<TurnActivityBody>(envelope.Body) is { } activity && activity.SessionId == _sessionId:
                _batch.Then(() => Activity(activity));
                break;
            case UiMethods.ApprovalRequested when IpcBody.Decode<ApprovalRequestedBody>(envelope.Body) is { } asked && asked.SessionId == _sessionId:
                _batch.Then(() => Transcript.Ask(TypedId.Format(asked.ApprovalId), open: true));
                break;
            case UiMethods.ApprovalClosed when IpcBody.Decode<ApprovalClosedBody>(envelope.Body) is { } closed:
                _batch.Then(() => Transcript.Ask(TypedId.Format(closed.ApprovalId), open: false));
                break;
            case UiMethods.TurnTool when IpcBody.Decode<TurnToolBody>(envelope.Body) is { } tool && tool.SessionId == _sessionId:
                var call = new LiveToolItem(tool.Tool, tool.State, tool.Summary, ConversationItems.SourcesOf(tool.Sources), tool.Description);
                _batch.Then(() =>
                {
                    if (call.IsRunning)
                    {
                        // A tool that starts ends the model's request: nothing is decoded while it runs.
                        Speed.Restart();
                    }

                    // A web step that starts lets go the sites of the one before; its own arrive as the Host contacts them (2026-12-03).
                    if (call.IsRunning && Ag1.Domain.Policy.AccessLevels.IsWebTool(call.Tool))
                    {
                        Transcript.Results?.Sites?.Started();
                    }

                    Transcript.Tool(TypedId.Format(tool.TurnId), call);
                });
                Reread(all: false);
                break;
            case WebMethods.Site when IpcBody.Decode<WebSiteBody>(envelope.Body) is { } site && site.SessionId == _sessionId:
                _batch.Then(() => Transcript.Results?.Sites?.Contact(site.Host, site.State));
                break;
            case UiMethods.JournalEvent when IpcBody.Decode<JournalEventBody>(envelope.Body) is { } stored && string.Equals(stored.Stream, _stream, StringComparison.Ordinal):
                if (string.Equals(stored.Type, EventTypes.TurnStarted, StringComparison.Ordinal) || string.Equals(stored.Type, EventTypes.TurnEnded, StringComparison.Ordinal))
                {
                    Reread(all: true);
                }

                break;
            case UiMethods.Resync:
                // Text was dropped: what arrived of the open turn is not whole, so the journal's words are read again.
                _batch.Then(() =>
                {
                    Speed.Restart();
                    Transcript.DropStream();
                });
                Reread(all: true);
                break;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _rereads.Writer.TryComplete();
        await _life.CancelAsync().ConfigureAwait(false);
        try
        {
            await _rereading.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Closed.
        }

        _life.Dispose();
    }

    /// <summary>Puts <paramref name="read"/>'s turns among those shown, by id (<see cref="TurnMerge"/>).</summary>
    internal static void Merge(ObservableCollection<TurnItem> shown, IReadOnlyList<TurnItem> read) => TurnMerge.Into(shown, read);

    /// <summary>The server's counters for a request: the live speed's sample, and the turn's rate (C18).</summary>
    private void Rate(TurnRateBody rate)
    {
        Speed.Sample(TypedId.Format(rate.TurnId), rate.Generated, rate.GeneratedMicros);
        Transcript.Rate(TypedId.Format(rate.TurnId), RateText.PerSecond(rate.Generated, rate.GeneratedMicros), rate.Generated);
        if (Transcript.Open is null)
        {
            // Counters given once at the request's end can come after the turn's end was read: that request has ended.
            Speed.Restart();
        }
    }

    /// <summary>What the model does that its streams do not show, for the running line (D-P8-65).</summary>
    private void Activity(TurnActivityBody activity)
    {
        if (!string.Equals(activity.State, TurnActivityStates.Drafting, StringComparison.Ordinal))
        {
            // A request sent, a prompt being read or a server away: no token is decoded now (D-P8-114).
            Speed.Restart();
        }

        Transcript.Activity(TypedId.Format(activity.TurnId), activity.State, activity.Tool ?? string.Empty, activity.Call ?? 0, activity.Chars ?? 0, activity.Target, activity.Processed ?? 0, activity.Total ?? 0);
    }

    private void Reread(bool all)
    {
        if (all)
        {
            Interlocked.Exchange(ref _wantAll, 1);
        }
        else
        {
            Interlocked.Exchange(ref _wantOpen, 1);
        }

        _rereads.Writer.TryWrite(true);
    }

    private Task<ConversationBody> ReadAsync(long? beforeSeq, int turns, CancellationToken cancellationToken) =>
        _connection.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(_sessionId, turns, beforeSeq), cancellationToken);

    private void Merge(ConversationBody read)
    {
        // The transcript first, so that whoever follows the Host's words of the turns sees the blocks they made.
        TurnItem[] items = [.. read.Turns.Select(ConversationItems.ItemOf)];
        Transcript.Apply(items);
        Merge(Turns, items);
        IsRunning = IsSending || Transcript.Open is not null;
        Offers.Settle(Transcript.Turns, IsRunning);
        if (Transcript.Open is null)
        {
            Speed.Restart();
        }

        if (!IsRunning && Queue.TakeNext() is { } next)
        {
            // The turn ended: the next follow-up goes now.
            _ = SendAsync(next.Text, next.PlanFirst, next.Attachments, next.Goal);
        }
    }

    private async Task RereadLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (await _rereads.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _rereads.Reader.TryRead(out _);
                bool all = Interlocked.Exchange(ref _wantAll, 0) == 1;
                if (!all && Interlocked.Exchange(ref _wantOpen, 0) == 0)
                {
                    continue;
                }

                if (all)
                {
                    Interlocked.Exchange(ref _wantOpen, 0);
                }

                try
                {
                    // A tool's event needs only the open turn, the newest: one turn is read, not twenty.
                    ConversationBody read = await ReadAsync(beforeSeq: null, all ? ConversationLimits.MaxTurns : 1, cancellationToken).ConfigureAwait(false);
                    _batch.Then(() =>
                    {
                        Transcript.Notice(null);
                        Merge(read);
                    });
                }
                catch (HostCallException refused)
                {
                    // One refusal does not end the reading (D18): it is said, and the next change reads again.
                    _batch.Then(() => Transcript.Notice(HostRefusals.Words(refused, "This conversation could not be read again.")));
                }
            }
        }
        catch (Exception ended) when (ended is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The connection ended or the conversation closed; the shell shows which.
        }
    }
}
