namespace Ag1.Providers;

/// <summary>
/// The two waits of a response (design spec P5.4 contract 2; plan revision 62, C6): the prefill wait from sending to
/// the first content, then the idle wait, which starts again with every read that brings bytes. Either one running out
/// cancels <see cref="Token"/>, and <see cref="TimedOut"/> says so; the caller's own cancellation is not a timeout.
/// </summary>
internal sealed class StreamWatch : IDisposable
{
    private readonly CancellationToken _caller;
    private readonly TimeSpan _idle;
    private readonly TimeSpan _prefill;
    private readonly CancellationTokenSource _timer;
    private readonly CancellationTokenSource _linked;
    private bool _content;

    public StreamWatch(TimeProvider time, int prefillMs, int idleMs, CancellationToken caller)
    {
        _caller = caller;
        _idle = TimeSpan.FromMilliseconds(idleMs);
        _prefill = TimeSpan.FromMilliseconds(prefillMs);
        _timer = new CancellationTokenSource(TimeSpan.FromMilliseconds(prefillMs), time);
        _linked = CancellationTokenSource.CreateLinkedTokenSource(caller, _timer.Token);
    }

    /// <summary>Cancelled when a wait runs out or the caller cancels.</summary>
    public CancellationToken Token => _linked.Token;

    /// <summary>Whether a wait ran out, and not the caller.</summary>
    public bool TimedOut => _timer.IsCancellationRequested && !_caller.IsCancellationRequested;

    /// <summary>The model's content began: the prefill wait is over and the idle wait starts.</summary>
    public void ContentBegan()
    {
        _content = true;
        Received();
    }

    /// <summary>Bytes arrived: once content has begun, the idle wait starts again.</summary>
    public void Received()
    {
        if (_content && !_timer.IsCancellationRequested)
        {
            _timer.CancelAfter(_idle);
        }
    }

    /// <summary>
    /// The server said how far it has read the prompt (2026-12-04, D-P8-74): before content, the prefill wait starts again, since a server that
    /// reports progress is working, however long the prompt.
    /// </summary>
    public void Progressed()
    {
        if (!_content && !_timer.IsCancellationRequested)
        {
            _timer.CancelAfter(_prefill);
        }
    }

    public void Dispose()
    {
        _linked.Dispose();
        _timer.Dispose();
    }
}
