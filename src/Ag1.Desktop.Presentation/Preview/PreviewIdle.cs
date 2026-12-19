using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Preview;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>Unloads only an invisible page, once its chat is idle, and reloads it on demand.</summary>
internal sealed class PreviewIdle(PreviewDesk desk, IUiDispatcher ui, TimeProvider time)
{
    private ITimer? _idle;
    private long _actions;
    private bool _asleep;

    /// <summary>Whether nobody can see the pane: the invisible desktop a headless run uses as its preview (set by the shell).</summary>
    internal bool Unseen { get; set; }

    /// <summary>Whether a turn of the chat runs now, as the Host says; while it does, or when it cannot be told, the page is kept.</summary>
    internal Func<string, CancellationToken, Task<bool>>? TurnRunningAsync { get; set; }

    /// <summary>Whether the page was let go and is loaded again by the chat's next action.</summary>
    internal bool Asleep => _asleep;

    internal async Task<bool> WakeAsync(IPreviewBrowser browser, PreviewRequestBody request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _actions);
        if (!_asleep)
        {
            return false;
        }

        _asleep = false;
        if (!string.Equals(request.Action, PreviewActions.Open, StringComparison.Ordinal)
            && string.Equals(desk.Page.SessionId, request.SessionId.ToString(), StringComparison.Ordinal) && desk.Page.IsOpen && desk.Page.Address is { } address)
        {
            _ = await browser.LoadAsync(address, cancellationToken).ConfigureAwait(true);
            return true;
        }

        return false;
    }

    /// <summary>The answer of an action that loaded the page again, with <see cref="PreviewDesk.WokenNote"/> first in what the model reads.</summary>
    internal static PreviewAnswerBody Woken(PreviewAnswerBody answer) =>
        answer.Refusal is { } refusal
            ? answer with { Refusal = PreviewDesk.WokenNote + "\n" + refusal }
            : answer with { Text = string.IsNullOrEmpty(answer.Text) ? PreviewDesk.WokenNote : PreviewDesk.WokenNote + "\n" + answer.Text };

    /// <summary>An action ended: the page is let go <see cref="PreviewDesk.IdleTime"/> from now, unless another action comes first.</summary>
    internal void Rest()
    {
        if (!Unseen || !desk.Page.IsOpen)
        {
            Interlocked.Exchange(ref _idle, null)?.Dispose();
            return;
        }

        long seen = Interlocked.Read(ref _actions);
        ITimer next = time.CreateTimer(static state => PreviewRunner.Observe(((Idle)state!).Desk.IdleAsync(((Idle)state!).Seen)), new Idle(this, seen), PreviewDesk.IdleTime, Timeout.InfiniteTimeSpan);
        Interlocked.Exchange(ref _idle, next)?.Dispose();
    }

    /// <summary>
    /// The idle time has passed since action <paramref name="seen"/>: a page nobody can see, of a chat with no turn running, is let go, on
    /// the UI thread, unless an action came meanwhile. A chat whose turn still runs is asked about again after another idle time.
    /// </summary>
    internal async Task IdleAsync(long seen)
    {
        if (!Unseen || _asleep || desk.Page.SessionId is not { } session || !desk.Page.IsOpen || Interlocked.Read(ref _actions) != seen)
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
            ui.Post(() =>
            {
                if (seen == Interlocked.Read(ref _actions))
                {
                    Rest();
                }
            });
            return;
        }

        ui.Post(() =>
        {
            if (Unseen && Interlocked.Read(ref _actions) == seen && !_asleep && desk.Page.IsOpen && string.Equals(desk.Page.SessionId, session, StringComparison.Ordinal) && desk.Browser is { } browser)
            {
                browser.Unload();
                _asleep = true;
            }
        });
    }

    /// <summary>What the idle timer carries: the desk and the action it follows.</summary>
    private sealed record Idle(PreviewIdle Desk, long Seen);
}
