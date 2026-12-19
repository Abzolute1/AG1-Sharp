using System.Threading.Channels;
using Ag1.Domain.Ids;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// Serializes a session's work. The single reader refreshes stale state before each request
/// and stays alive after a failed request. Closing stops admission before cancelling the turn.
/// </summary>
internal sealed class SessionMailbox : IAsyncDisposable
{
    private const int MailboxCapacity = 256;

    private readonly Channel<Func<Task>> _mailbox = Channel.CreateBounded<Func<Task>>(new BoundedChannelOptions(MailboxCapacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });
    private readonly CancellationTokenSource _closing = new();
    private readonly Task _loop;
    private int _stopped;
    private readonly SessionId _sessionId;
    private readonly Func<Task> _beforeWork;

    public SessionMailbox(SessionId sessionId, Func<Task> beforeWork)
    {
        _sessionId = sessionId;
        _beforeWork = beforeWork;
        _loop = Task.Run(RunAsync);
    }

    public CancellationToken Closing => _closing.Token;

    /// <summary>Best effort for stop notifications already queued by the job tracker.</summary>
    public void TryNotify(Func<Task> notification) => _mailbox.Writer.TryWrite(notification);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            await _loop.ConfigureAwait(false);
            return;
        }

        _mailbox.Writer.TryComplete();
        await _closing.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
        _closing.Dispose();
    }

    /// <summary>Queues work for the session's task and returns its result. The queue is bounded: a full one makes the caller wait.</summary>
    public async Task<T> PostAsync<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await _mailbox.Writer.WriteAsync(async () =>
            {
                // Whatever the work ends with, thrown at once or later, is the caller's result (audit 2026-12-02 K5).
                Task<T> running = Unexpected.Start(async () =>
                {
                    await _beforeWork().ConfigureAwait(false);
                    return await work().ConfigureAwait(false);
                });
                await Task.WhenAny(running).ConfigureAwait(false);
                done.SetFromTask(running);
            }).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            throw new ObjectDisposedException(nameof(SessionActor), $"The actor of session {_sessionId} has stopped.");
        }

        return await done.Task.ConfigureAwait(false);
    }

    private async Task RunAsync()
    {
        await foreach (Func<Task> item in _mailbox.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                await item().ConfigureAwait(false);
            }
            catch (Exception defect) when (!Unexpected.IsFatal(defect))
            {
                // One item's defect ends that item and not the actor: the mailbox goes on to the next (audit 2026-12-02 K5).
            }
        }
    }
}
