using System.Collections.ObjectModel;
using System.Threading.Channels;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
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
    private readonly ConversationEvents _events;
    private readonly CancellationTokenSource _life = new();
    private readonly Channel<bool> _rereads = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly Task _rereading;
    private readonly StreamBatch _batch;
    // Separate from view lifetime. Closing the view leaves a send alive on the Host.
    private CancellationTokenSource? _sending;
    private int _wantAll;
    private int _wantOpen;

    /// <summary>The conversation of <paramref name="sessionId"/>, read through <paramref name="connection"/>.</summary>
    public ConversationViewModel(HostConnection connection, IUiDispatcher ui, string sessionId, TimeProvider? time = null)
    {
        _connection = connection;
        _ui = ui;
        _sessionId = Ag1.Domain.Ids.SessionId.Parse(sessionId);
        SessionId = sessionId;
        Update = new TurnUpdate(connection, _sessionId, () => Reread(all: false));
        Speed = new DecodeSpeed(time ?? TimeProvider.System);
        Transcript = new TranscriptViewModel(time ?? TimeProvider.System) { Results = new CallResults(connection, ui, _sessionId) { Sites = SiteMarks.Over(connection, ui) } };
        _batch = new StreamBatch(ui, Transcript.Text, Transcript.Thinking);
        _events = new ConversationEvents(_sessionId, _batch, Transcript, Speed, Reread);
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

    /// <summary>An update offered before the running turn's next model request.</summary>
    public TurnUpdate Update { get; }

    /// <summary>The files attached to the message being written, sent with it.</summary>
    public Attachments Attachments { get; init; } = new();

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
    /// session never cancels it. Stop targets the request that started it. With <paramref name="planFirst"/> it starts a goal in
    /// plan-first mode instead, its objective the message (C33); with <paramref name="goal"/> a goal that works at once, with its criteria
    /// and budgets (row D-P8-87). <paramref name="attachments"/> go with a message as <c>prompt.send</c> names them; a goal takes none.
    /// <paramref name="offer"/> is the reply of a decision card pressed to send it (2026-12-10); any message takes the cards' buttons away.
    /// False when the Host did not take the message (refused, or the connection ended under it before its turn was seen), so that its
    /// words can be given back. A message, not a plan or goal, shows at once as the owner's bubble (<see cref="Pend"/>) until its turn does.
    /// </summary>
    public Task<bool> SendAsync(string prompt, bool planFirst = false, IReadOnlyList<string>? attachments = null, Goals.GoalRequest? goal = null, PromptOfferBody? offer = null) =>
        SendCoreAsync(prompt, planFirst, attachments, goal, offer, queued: null);

    private async Task<bool> SendCoreAsync(string prompt, bool planFirst, IReadOnlyList<string>? attachments, Goals.GoalRequest? goal, PromptOfferBody? offer, QueuedPrompt? queued)
    {
        string text = prompt?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return true;
        }

        using var stop = new CancellationTokenSource();
        if (IsRunning || Interlocked.CompareExchange(ref _sending, stop, null) is not null)
        {
            Enqueue(queued, text, planFirst, attachments, goal);
            return true;
        }

        // Whether the Host took it is known from its turn once seen (connection ended) or its refusal; nothing of a message before counts.
        bool pends = !planFirst && goal is null;
        BeginSend(text, pends);
        string? notice;
        bool taken = true;
        try
        {
            // With Plan chosen under the input (C33), the message starts a goal in plan-first mode: the model investigates,
            // and its plan waits for the owner's approval.
            TurnResultBody result = planFirst || goal is not null
                ? await _connection.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, goal?.Body(_sessionId, text) ?? new GoalStartBody(_sessionId, text, Mode: GoalModes.PlanFirst), stop.Token).ConfigureAwait(false)
                : await _connection.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(_sessionId, text, attachments, offer), stop.Token).ConfigureAwait(false);
            taken = pends || !await FailedBeforeGoalAsync(result).ConfigureAwait(false);
            notice = taken ? TurnNotices.Of(result) : TurnNotices.NotStarted(result, planFirst);
        }
        catch (HostCallException refused) when (stop.IsCancellationRequested && string.Equals(refused.Code, Ag1.Domain.Errors.ErrorCodes.ToolCancelled.Value, StringComparison.Ordinal))
        {
            // Cancellation reached the Host before the actor journaled a turn.
            // Give an unaccepted draft back and avoid a misleading service error.
            taken = pends && Transcript.Pending.Taken;
            notice = "Stopped.";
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
            Interlocked.Exchange(ref _sending, null);
        }

        if (_life.IsCancellationRequested)
        {
            return taken;
        }

        // Enter and leave the sending state on the same queue as the transcript reads.
        // A pending stream flush can otherwise consume both the turn end and our final
        // read before the UI sees IsSending=false, leaving Stop visible forever.
        _batch.Then(() =>
        {
            IsSending = false;
            Notice = notice;
            if (!taken)
            {
                Transcript.Pending.Withdraw(text);
                if (queued is not null)
                {
                    Queue.Items.Insert(0, queued with { Held = true });
                }
            }
        });
        Reread(all: true);
        return taken;
    }

    /// <summary>
    /// Shows <paramref name="prompt"/> at once as the owner's bubble, before anything is asked of the Host or the model (the owner,
    /// 2026-12-13); on the UI thread. False when it would be queued behind a running turn, which shows it in the queue instead.
    /// </summary>
    public bool Pend(string prompt) => !IsRunning && Volatile.Read(ref _sending) is null && prompt?.Trim() is { Length: > 0 } text && Transcript.Pending.Show(text);

    /// <summary>
    /// Stops this view's own in-flight RPC by id, including during admission before a running turn is visible.
    /// A turn found already running, including one sent by another client, is stopped through <c>turn.stop</c>.
    /// What is queued stays queued until the turn ends.
    /// </summary>
    public async Task StopAsync()
    {
        if (Volatile.Read(ref _sending) is { } own)
        {
            try
            {
                await own.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // This send just ended. Never let a late click cancel the next one.
            }

            return;
        }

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

    /// <summary>Queues Host events for this conversation in arrival order.</summary>
    public void OnEvent(Envelope envelope) => _events.OnEvent(envelope);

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

        SendNext();
    }

    private void SendNext()
    {
        if (!IsRunning && Volatile.Read(ref _sending) is null && Queue.TakeNext() is { } next)
        {
            // The turn ended: the next follow-up goes now.
            _ = SendCoreAsync(next.Text, next.PlanFirst, next.Attachments, next.Goal, offer: null, next);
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
