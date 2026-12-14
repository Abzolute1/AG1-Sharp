using Ag1.Contracts.Ipc;
using Ag1.Domain.Preview;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// A page nobody can see stops once no turn of its chat runs (2026-12-12; handoff 10.48: the invisible desktop of a headless run was still
/// drawing a three.js game 75 minutes after its goal ended, a quarter of the GPU). <see cref="IdleTime"/> after the pane's last action, on
/// the desk's clock, a page of the invisible desktop whose chat has no turn running is let go; the chat's next action other than open loads
/// it again first, so the model sees no more than a reload. A pane the owner can see is never let go here: closing it is theirs.
/// </summary>
public sealed partial class PreviewDesk
{
    /// <summary>How long after the pane's last action a page nobody can see is let go when no turn of its chat runs.</summary>
    public static readonly TimeSpan IdleTime = TimeSpan.FromMinutes(2);

    private ITimer? _idle;
    private long _actions;
    private bool _asleep;

    /// <summary>Whether nobody can see the pane: the invisible desktop a headless run uses as its preview (set by the shell).</summary>
    internal bool Unseen { get; set; }

    /// <summary>Whether a turn of the chat runs now, as the Host says; while it does, or when it cannot be told, the page is kept.</summary>
    internal Func<string, CancellationToken, Task<bool>>? TurnRunningAsync { get; set; }

    /// <summary>Whether the page was let go and is loaded again by the chat's next action.</summary>
    internal bool Asleep => _asleep;

    /// <summary>
    /// What the model reads first in the answer of an action that loaded a let-go page again: what it did on the page before is gone, so it
    /// does not act on state that no longer exists.
    /// </summary>
    public const string WokenNote =
        "note: this page had been let go while no turn ran and was loaded again before this action; what was on it before (clicks, typed text, script state) is gone.";

    /// <summary>
    /// An action begins: a let-go page of its chat is loaded again first, at the address it had; true when it was. Called on the UI thread.
    /// </summary>
    private async Task<bool> WakeAsync(IPreviewBrowser browser, PreviewRequestBody request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _actions);
        if (!_asleep)
        {
            return false;
        }

        _asleep = false;
        if (!string.Equals(request.Action, PreviewActions.Open, StringComparison.Ordinal)
            && string.Equals(Page.SessionId, request.SessionId.ToString(), StringComparison.Ordinal) && Page.IsOpen && Page.Address is { } address)
        {
            _ = await browser.LoadAsync(address, cancellationToken).ConfigureAwait(true);
            return true;
        }

        return false;
    }

    /// <summary>The answer of an action that loaded the page again, with <see cref="WokenNote"/> first in what the model reads.</summary>
    private static PreviewAnswerBody Woken(PreviewAnswerBody answer) =>
        answer.Refusal is { } refusal
            ? answer with { Refusal = WokenNote + "\n" + refusal }
            : answer with { Text = string.IsNullOrEmpty(answer.Text) ? WokenNote : WokenNote + "\n" + answer.Text };

    /// <summary>An action ended: the page is let go <see cref="IdleTime"/> from now, unless another action comes first.</summary>
    private void Rest()
    {
        long seen = Interlocked.Read(ref _actions);
        ITimer next = _time.CreateTimer(static state => Observe(((Idle)state!).Desk.IdleAsync(((Idle)state!).Seen)), new Idle(this, seen), IdleTime, Timeout.InfiniteTimeSpan);
        Interlocked.Exchange(ref _idle, next)?.Dispose();
    }

    /// <summary>
    /// The idle time has passed since action <paramref name="seen"/>: a page nobody can see, of a chat with no turn running, is let go, on
    /// the UI thread, unless an action came meanwhile. A chat whose turn still runs is asked about again after another idle time.
    /// </summary>
    internal async Task IdleAsync(long seen)
    {
        if (!Unseen || _asleep || Page.SessionId is not { } session || !Page.IsOpen || Interlocked.Read(ref _actions) != seen)
        {
            return;
        }

        bool running;
        try
        {
            running = TurnRunningAsync is not { } ask || await ask(session, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception unknown) when (unknown is HostCallException or IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            running = true;
        }

        if (running)
        {
            _ui.Post(Rest);
            return;
        }

        _ui.Post(() =>
        {
            if (Interlocked.Read(ref _actions) == seen && !_asleep && Page.IsOpen && string.Equals(Page.SessionId, session, StringComparison.Ordinal) && _browser is { } browser)
            {
                browser.Unload();
                _asleep = true;
            }
        });
    }

    /// <summary>What the idle timer carries: the desk and the action it follows.</summary>
    private sealed record Idle(PreviewDesk Desk, long Seen);
}
