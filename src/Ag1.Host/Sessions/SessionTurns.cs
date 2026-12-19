using System.Collections.Concurrent;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Pipes;
using Ag1.Kernel.Turns;

namespace Ag1.Host.Sessions;

/// <summary>
/// The turns the Host runs for its clients (audit 2026-12-02, P7): a turn belongs to its session, not to the connection that sent
/// it. When that client leaves, the window closed or restarted, the turn goes on; a client that comes back reads the session as it
/// stands and follows the stream from there. Only an explicit stop cancels a turn: the <c>cancel</c> of the request that sent it,
/// from a connection that is still there, or <c>turn.stop</c> from any client.
/// </summary>
internal sealed class SessionTurns
{
    private readonly ConcurrentDictionary<SessionId, int> _running = new();

    /// <summary>
    /// Told when the last of a session's runs ends (plan revision 171): a goal's turns run as one, and the journal's last
    /// <c>turn.ended</c> comes before the run has ended, so a client that read the session then reads it again.
    /// </summary>
    public Action<SessionId>? Settled { get; set; }

    /// <summary>Whether a turn the Host was sent for <paramref name="sessionId"/> has not ended yet, running or queued.</summary>
    public bool IsRunning(SessionId sessionId) => _running.TryGetValue(sessionId, out int count) && count > 0;

    /// <summary>
    /// Claim the session before any work that could queue behind an existing turn. A click to generate an
    /// image must never become a deferred provider request. The actor owns the actual cancellation source.
    /// </summary>
    public async Task<T> RunImageAsync<T>(SessionId sessionId, Func<Task<T>> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (!_running.TryAdd(sessionId, 1) && !_running.TryUpdate(sessionId, 1, 0))
        {
            throw new Ag1Exception(ErrorCodes.SessionNotActive, "Wait for this chat to finish or stop it before creating an image.");
        }

        try
        {
            return await run().ConfigureAwait(false);
        }
        finally
        {
            Ended(sessionId);
        }
    }

    /// <summary>
    /// Starts a turn with <paramref name="start"/> and answers with how it ended. When <paramref name="request"/> is cancelled by the
    /// client's own <c>cancel</c>, the turn is stopped and its end is the answer; when it is cancelled because the connection went
    /// away, the request ends and the turn runs on.
    /// </summary>
    public async Task<TurnResult> RunAsync(ClientConnection from, SessionId sessionId, Func<CancellationToken, Task<TurnResult>> start, CancellationToken request)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(start);
        CancellationTokenSource? starting = new();
        CancellationTokenSource stop;
        Task<TurnResult>? turn = null;
        _running.AddOrUpdate(sessionId, 1, static (_, count) => count + 1);
        try
        {
            turn = start(starting.Token);
            stop = starting;
            starting = null;
        }
        finally
        {
            // A turn that did not start leaves nothing the stop could reach.
            starting?.Dispose();
            if (turn is null)
            {
                Ended(sessionId);
            }
        }

        _ = turn.ContinueWith(
            (ended, state) =>
            {
                // What a turn nobody waits for any more ended with is observed here; the journal holds how it ended.
                _ = ended.Exception;
                Ended(sessionId);
                ((CancellationTokenSource)state!).Dispose();
            },
            stop,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        await using CancellationTokenRegistration asked = request.Register(() =>
        {
            if (!from.IsClosing)
            {
                Cancel(stop);
            }
        });
        try
        {
            return await turn.WaitAsync(request).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!turn.IsCompleted && !from.IsClosing)
        {
            // The client stopped the turn: it ends as cancelled, and that is the answer.
            return await turn.ConfigureAwait(false);
        }
    }

    private static void Cancel(CancellationTokenSource stop)
    {
        try
        {
            stop.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The turn ended between the look and the cancel.
        }
    }

    private void Ended(SessionId sessionId)
    {
        if (_running.AddOrUpdate(sessionId, 0, static (_, count) => Math.Max(0, count - 1)) == 0)
        {
            Settled?.Invoke(sessionId);
        }
    }
}
