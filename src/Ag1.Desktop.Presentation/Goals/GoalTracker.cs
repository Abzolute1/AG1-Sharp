using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading.Channels;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Goals;

/// <summary>
/// The goal tracker of the session panel (plan revision 165, row D-P8-87): the session's latest goal as <c>goal.read</c> gives it, read
/// again whenever its session's journal grows by an event that moves the goal, spends its budget, records a check or opens or ends a
/// turn, and on a resync. Between reads only the time it has worked moves on, from the Host's own count, while the Host says its clock
/// runs: no read is made on a timer. Cancel, Resume and Keep going are the Host's methods; the Host asks what it asks in the approval
/// sheet.
/// </summary>
public sealed partial class GoalTracker : ObservableObject, IAsyncDisposable
{
    /// <summary>How often the time worked moves on while the clock runs, between the Host's reads.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(30);

    private readonly HostConnection _connection;
    private readonly IUiDispatcher _ui;
    private readonly SessionId _sessionId;
    private readonly string _stream;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _life = new();
    private readonly Channel<bool> _rereads = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly Task _rereading;
    private ITimer? _clock;
    private GoalStateBody? _goal;
    private DateTimeOffset _readAt;

    public GoalTracker(HostConnection connection, IUiDispatcher ui, SessionId sessionId, TimeProvider? time = null)
    {
        _connection = connection;
        _ui = ui;
        _sessionId = sessionId;
        _stream = StreamId.ForSession(sessionId).ToString();
        _time = time ?? TimeProvider.System;
        _rereads.Writer.TryWrite(true);
        _rereading = RereadLoopAsync(_life.Token);
    }

    /// <summary>Whether the session has a goal, at work or ended.</summary>
    [ObservableProperty]
    public partial bool HasGoal { get; private set; }

    /// <summary>Whether the goal has not ended.</summary>
    [ObservableProperty]
    public partial bool IsLive { get; private set; }

    /// <summary>What the goal is to achieve, whole.</summary>
    [ObservableProperty]
    public partial string Objective { get; private set; } = string.Empty;

    /// <summary>Its state's name: <c>Working</c>, <c>Out of budget</c>, <c>Done</c>.</summary>
    [ObservableProperty]
    public partial string StateTitle { get; private set; } = string.Empty;

    /// <summary>One sentence of what the state means and what may be done.</summary>
    [ObservableProperty]
    public partial string StateLine { get; private set; } = string.Empty;

    /// <summary>The budget's name, <c>Overnight budget</c>, how long ago it started, and the turn it is on.</summary>
    [ObservableProperty]
    public partial string BudgetLine { get; private set; } = string.Empty;

    /// <summary>What the Host answered to an action that it refused, or how a check of the checks stands; empty otherwise.</summary>
    [ObservableProperty]
    public partial string Notice { get; private set; } = string.Empty;

    /// <summary>Whether an action is on its way to the Host.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCancel), nameof(CanResume), nameof(CanKeepGoing), nameof(CanPause), nameof(CanRaise))]
    public partial bool IsActing { get; private set; }

    /// <summary>The four budgets: time, requests, tool calls and tokens.</summary>
    public ObservableCollection<GoalMeter> Meters { get; } = [];

    /// <summary>The acceptance criteria, as the owner wrote them.</summary>
    public ObservableCollection<string> Criteria { get; } = [];

    /// <summary>The checks pinned at the goal's start, with their latest results.</summary>
    public ObservableCollection<GoalCheck> Checks { get; } = [];

    /// <summary>Whether there are criteria to show.</summary>
    public bool HasCriteria => Criteria.Count > 0;

    /// <summary>What the Checks part says when the folder has no checks; empty when it has.</summary>
    public string ChecksNote => HasGoal && Checks.Count == 0 ? "No checks were found in this folder, so the finished work will wait for your review." : string.Empty;

    /// <summary>Whether Cancel applies: the goal has not ended, and does not wait for a review, which is answered instead.</summary>
    public bool CanCancel => !IsActing && _goal is { } goal && !GoalWords.Ended(goal.Phase) && goal.Phase is not "reviewRequired";

    /// <summary>
    /// Whether Resume applies: the goal is paused by the owner or stalled for a reason other than a limit; one paused at a limit is given
    /// more, or continues without limit, instead (row D-P8-115).
    /// </summary>
    public bool CanResume => !IsActing && _goal is { Phase: "stalled" } goal && !GoalWords.AtLimit(goal) && _connection.IsOwner;

    /// <summary>Whether Pause applies: the goal works or checks its work, and this is the owner's window (row D-P8-115).</summary>
    public bool CanPause => !IsActing && _goal is { Phase: "executing" or "verifying" } && _connection.IsOwner;

    /// <summary>Whether Add more and Continue without limit apply: the goal is paused at a limit of its budget (row D-P8-115).</summary>
    public bool CanRaise => !IsActing && GoalWords.AtLimit(_goal) && _connection.IsOwner;

    /// <summary>Whether Keep going applies: the goal is at work and no turn of it runs.</summary>
    public bool CanKeepGoing => !IsActing && _goal is { Phase: "executing" or "verifying" or "committing", TurnOpen: false };

    /// <summary>The latest goal as the Host gave it; null when there is none.</summary>
    public GoalStateBody? Goal => _goal;

    /// <summary>One event of the subscription; called on the connection's reading thread.</summary>
    public void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.Equals(envelope.Method, UiMethods.Resync, StringComparison.Ordinal)
            || (string.Equals(envelope.Method, SessionMethods.Changed, StringComparison.Ordinal) && IpcBody.Decode<SessionChangedBody>(envelope.Body).SessionId == _sessionId)
            || (string.Equals(envelope.Method, UiMethods.JournalEvent, StringComparison.Ordinal)
                && IpcBody.Decode<JournalEventBody>(envelope.Body) is { } stored
                && string.Equals(stored.Stream, _stream, StringComparison.Ordinal)
                && Moves(stored.Type)))
        {
            _rereads.Writer.TryWrite(true);
        }
    }

    /// <summary>Whether a journal event changes what <c>goal.read</c> says (and <c>session.changed</c>, sent when the Host's run of the session ends, does too): the goal moves, spends, is checked, or a turn opens or ends.</summary>
    public static bool Moves(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.StartsWith("goal.", StringComparison.Ordinal) || type.StartsWith("budget.", StringComparison.Ordinal) || type.StartsWith("plan.", StringComparison.Ordinal)
            || type.StartsWith("approval.", StringComparison.Ordinal)
            || type is EventTypes.VerifyRecorded or EventTypes.TurnStarted or EventTypes.TurnEnded;
    }

    /// <summary>Reads the goal now.</summary>
    public async Task ReadAsync(CancellationToken cancellationToken)
    {
        GoalStatusBody status = await _connection.CallAsync<GoalReadBody, GoalStatusBody>(UiMethods.GoalRead, new GoalReadBody(_sessionId), cancellationToken).ConfigureAwait(false);
        _ui.Post(() => Show(status.Goal));
    }

    /// <summary>
    /// Cancels the goal through <c>goal.cancel</c>: it is abandoned, and what it changed stays. A goal cancels between turns, so a turn
    /// of it that runs is stopped first, through <c>turn.stop</c>.
    /// </summary>
    public Task CancelAsync(CancellationToken cancellationToken) => ActAsync(
        async () =>
        {
            if (_goal is { TurnOpen: true })
            {
                await _connection.CallAsync<SessionRefBody, TurnStopResultBody>(UiMethods.TurnStop, new SessionRefBody(_sessionId), cancellationToken).ConfigureAwait(false);
            }

            return await _connection.CallAsync<GoalCancelBody, EmptyBody>(UiMethods.GoalCancel, new GoalCancelBody(_sessionId), cancellationToken).ConfigureAwait(false);
        },
        "The goal was not cancelled.");

    /// <summary>
    /// Resumes the stalled goal through <c>goal.resume</c>; one stalled because requests never reported their usage has them reviewed
    /// first through <c>budget.resolve</c>, which the Host asks about as it asks about the resume.
    /// </summary>
    public Task ResumeAsync(CancellationToken cancellationToken) => ActAsync(
        async () =>
        {
            if (_goal is { StallReason: "usageUnresolved" })
            {
                await _connection.CallAsync<SessionRefBody, BudgetResolveResultBody>(UiMethods.BudgetResolve, new SessionRefBody(_sessionId), cancellationToken).ConfigureAwait(false);
            }

            return await _connection.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalResume, new GoalResumeBody(_sessionId), cancellationToken).ConfigureAwait(false);
        },
        "The goal was not resumed.");

    /// <summary>Pauses the goal through <c>goal.pause</c> (row D-P8-115): its turn stops now, and nothing continues it until it is resumed.</summary>
    public Task PauseAsync(CancellationToken cancellationToken) => ActAsync(
        () => _connection.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalPause, new GoalResumeBody(_sessionId), cancellationToken),
        "The goal was not paused.");

    /// <summary>
    /// Resumes a goal paused at its limit under <paramref name="limits"/>, its new limits counted from its start, a member left out with
    /// none (row D-P8-115); the Host asks what it asks about a resume, and carries the goal on.
    /// </summary>
    public Task AddMoreAsync(GoalBudgetBody limits, CancellationToken cancellationToken) => ActAsync(
        () => _connection.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalResume, new GoalResumeBody(_sessionId, limits), cancellationToken),
        "The goal was not resumed.");

    /// <summary>Resumes a goal paused at its limit with no limit at all (row D-P8-115).</summary>
    public Task ContinueWithoutLimitAsync(CancellationToken cancellationToken) => AddMoreAsync(new GoalBudgetBody(), cancellationToken);

    /// <summary>
    /// What Add more offers first (row D-P8-115): each limit the goal has, twice what it was, so that as much again is added; a budget
    /// without a limit stays without one.
    /// </summary>
    public static GoalBudgetBody More(GoalBudgetBody limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return new GoalBudgetBody(
            limits.Tokens is { } tokens ? Twice(tokens) : null,
            limits.WallClockMs is { } time ? Twice(time) : null,
            limits.ToolCalls is { } tools ? (int)Math.Min(Twice(tools), int.MaxValue - 1) : null,
            limits.ModelRequests is { } requests ? (int)Math.Min(Twice(requests), int.MaxValue - 1) : null);
    }

    private static long Twice(long limit) => limit > long.MaxValue / 2 ? long.MaxValue - 1 : limit * 2;

    /// <summary>Shows <paramref name="goal"/>, as of now.</summary>
    public void Show(GoalStateBody? goal)
    {
        _goal = goal;
        _readAt = _time.GetUtcNow();
        HasGoal = goal is not null;
        IsLive = goal is not null && !GoalWords.Ended(goal.Phase);
        Objective = goal?.Objective ?? string.Empty;
        (StateTitle, StateLine) = goal is null ? (string.Empty, string.Empty) : GoalWords.State(goal);
        Replace(Criteria, goal?.Criteria ?? []);
        Replace(Checks, goal is null ? [] : [.. goal.Verifiers.Select(CheckOf)]);
        Measure();
        OnPropertyChanged(nameof(HasCriteria));
        OnPropertyChanged(nameof(ChecksNote));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CanResume));
        OnPropertyChanged(nameof(CanKeepGoing));
        OnPropertyChanged(nameof(CanPause));
        OnPropertyChanged(nameof(CanRaise));
        OnPropertyChanged(nameof(Goal));
        Follow(goal?.ClockRunning == true);
    }

    /// <summary>
    /// The four meters of <paramref name="goal"/>, its time worked <paramref name="elapsedMs"/>: what is spent of each limit, or what is
    /// spent alone where there is no limit (row D-P8-115).
    /// </summary>
    public static IReadOnlyList<GoalMeter> MetersOf(GoalStateBody goal, long elapsedMs)
    {
        ArgumentNullException.ThrowIfNull(goal);
        GoalBudgetBody limits = goal.Limits;
        GoalBudgetBody spent = goal.Spent;
        long requests = spent.ModelRequests ?? 0, tools = spent.ToolCalls ?? 0, tokens = spent.Tokens ?? 0;
        return
        [
            new("Time", GoalWords.Duration(elapsedMs) + (limits.WallClockMs is { } time ? " of " + GoalWords.Duration(time) : string.Empty), GoalWords.Share(elapsedMs, limits.WallClockMs), "time", limits.WallClockMs is not null),
            new("Requests", Of(requests, limits.ModelRequests), GoalWords.Share(requests, limits.ModelRequests), "requests", limits.ModelRequests is not null),
            new("Tool calls", Of(tools, limits.ToolCalls), GoalWords.Share(tools, limits.ToolCalls), "tools", limits.ToolCalls is not null),
            new("Tokens", GoalWords.Compact(tokens) + (limits.Tokens is { } most ? " of " + GoalWords.Compact(most) : " tokens"), GoalWords.Share(tokens, limits.Tokens), "tokens", limits.Tokens is not null),
        ];
    }

    public async ValueTask DisposeAsync()
    {
        _rereads.Writer.TryComplete();
        await _life.CancelAsync().ConfigureAwait(false);
        _clock?.Dispose();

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

    private static string Of(long spent, long? limit) =>
        spent.ToString("N0", CultureInfo.CurrentCulture) + (limit is { } most ? " of " + most.ToString("N0", CultureInfo.CurrentCulture) : string.Empty);

    private static GoalCheck CheckOf(GoalVerifierBody verifier) => new(
        verifier.Id,
        GoalWords.Check(verifier),
        verifier.AtUtc is { } at ? at.ToLocalTime().ToString("t", CultureInfo.CurrentCulture) : string.Empty,
        string.Equals(verifier.Status, "passed", StringComparison.Ordinal) && !verifier.Stale);

    private static void Replace<T>(ObservableCollection<T> shown, IReadOnlyList<T> latest)
    {
        if (shown.SequenceEqual(latest))
        {
            return;
        }

        // In place where the count holds, so that the lines a reader is on stay where they are.
        while (shown.Count > latest.Count)
        {
            shown.RemoveAt(shown.Count - 1);
        }

        for (int index = 0; index < latest.Count; index++)
        {
            if (index < shown.Count)
            {
                if (!Equals(shown[index], latest[index]))
                {
                    shown[index] = latest[index];
                }
            }
            else
            {
                shown.Add(latest[index]);
            }
        }
    }

    /// <summary>The meters and the budget's line as of now: the time worked moves on from the Host's count while its clock runs.</summary>
    private void Measure()
    {
        if (_goal is not { } goal)
        {
            Replace(Meters, []);
            BudgetLine = string.Empty;
            return;
        }

        long elapsed = (goal.Spent.WallClockMs ?? 0) + (goal.ClockRunning ? (long)Math.Max(0, (_time.GetUtcNow() - _readAt).TotalMilliseconds) : 0);
        Replace(Meters, MetersOf(goal, goal.Limits.WallClockMs is { } most ? Math.Min(elapsed, most) : elapsed));
        string ago = SessionItem.Ago(_time.GetUtcNow() - goal.StartedUtc);
        string turn = goal.Turns > 0 ? string.Create(CultureInfo.CurrentCulture, $" · turn {goal.Turns}") : string.Empty;
        BudgetLine = GoalWords.BudgetName(goal.Limits) + " · started " + (ago is "just now" or "yesterday" ? ago : ago + " ago") + turn;
    }

    /// <summary>Starts the local tick of the time worked while the Host's clock runs, and stops it when it does not.</summary>
    private void Follow(bool running)
    {
        if (running && _clock is null && !_life.IsCancellationRequested)
        {
            _clock = _time.CreateTimer(_ => _ui.Post(Measure), null, Tick, Tick);
        }
        else if (!running && _clock is { } clock)
        {
            _clock = null;
            clock.Dispose();
        }
    }

    private async Task ActAsync<T>(Func<Task<T>> act, string unmapped)
    {
        _ui.Post(() =>
        {
            IsActing = true;
            Notice = string.Empty;
        });
        string notice = string.Empty;
        try
        {
            await act().ConfigureAwait(false);
        }
        catch (HostCallException refused)
        {
            notice = HostRefusals.Words(refused, unmapped);
        }
        catch (Exception ended) when (ended is OperationCanceledException or IOException or ObjectDisposedException)
        {
            notice = _life.IsCancellationRequested ? string.Empty : "The connection to the background service ended first.";
        }

        _ui.Post(() =>
        {
            IsActing = false;
            Notice = notice;
        });
        _rereads.Writer.TryWrite(true);
    }

    private async Task RereadLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (await _rereads.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _rereads.Reader.TryRead(out _);
                try
                {
                    await ReadAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (HostCallException)
                {
                    // A Host without goal.read, or one that refused this read: what was shown stays, and the next change reads again.
                }
            }
        }
        catch (Exception ended) when (ended is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The connection ended or the session closed; the shell shows which.
        }
    }
}
