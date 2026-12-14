using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Events;
using Ag1.Journal;

namespace Ag1.Host;

/// <summary>
/// What the Host does when its journal stops writing (audit J1, J4), and what <c>host.status</c> says about it. A storage
/// failure - the disk briefly full, a lock held too long, an I/O error - is answered as a restart would answer it, without
/// one: every loaded session is let go, then the journal is opened again on a new epoch, whose recovery fences the failed
/// epoch and makes its unfinished work terminal, and subscribers are told of the new events. While that fails for the same
/// kind of reason it is tried again, after 1, 2, 5 and 15 seconds and then every minute, so the Host writes again once the
/// disk has room. An integrity failure, at start or on a reopen, is not retried: the journal stays read-only and the status
/// says why and how to repair it. A fenced writer is never reopened.
/// </summary>
internal sealed class JournalHealth : IAsyncDisposable
{
    private readonly JournalWriter _writer;
    private readonly Func<CancellationToken, Task> _unloadSessions;
    private readonly EventHub _hub;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _stopping = new();
    private Task _watching = Task.CompletedTask;
    private JournalStatus _status;

    /// <summary>Watches <paramref name="writer"/>; <paramref name="unloadSessions"/> lets every loaded session go before a reopen.</summary>
    public JournalHealth(JournalWriter writer, Func<CancellationToken, Task> unloadSessions, EventHub hub, TimeProvider time)
    {
        _writer = writer;
        _unloadSessions = unloadSessions;
        _hub = hub;
        _time = time;
        _status = writer.Fault is { } fault ? StatusOf(fault) : JournalStatus.Writing;
    }

    /// <summary>The journal's state now: <see cref="JournalStatus.Writing"/>, or why it does not write.</summary>
    public JournalStatus Status => Volatile.Read(ref _status);

    /// <summary>Begins to watch; a writer that does not write already is handled at once.</summary>
    public void Start() => _watching = Task.Run(WatchAsync);

    /// <summary>Stops watching; a reopen in progress is abandoned at its next wait.</summary>
    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        await _watching.ConfigureAwait(false);
        _stopping.Dispose();
    }

    /// <summary>The wait before the next attempt to reopen, after <paramref name="failed"/> attempts have failed.</summary>
    internal static TimeSpan Backoff(int failed) => failed switch
    {
        0 => TimeSpan.FromSeconds(1),
        1 => TimeSpan.FromSeconds(2),
        2 => TimeSpan.FromSeconds(5),
        3 => TimeSpan.FromSeconds(15),
        _ => TimeSpan.FromMinutes(1),
    };

    /// <summary>A storage failure is worth another epoch; an integrity failure, a read-only journal and fencing are not.</summary>
    private static bool Retried(JournalException fault) => fault.Code == ErrorCodes.JournalStorageFailure;

    private static JournalStatus StatusOf(JournalException fault) =>
        new(Retried(fault) ? HostJournalStates.Recovering : HostJournalStates.ReadOnly, fault.Code, fault.Message);

    private async Task WatchAsync()
    {
        CancellationToken stopping = _stopping.Token;
        try
        {
            while (await RecoverAsync(await _writer.WaitForFaultAsync(stopping).ConfigureAwait(false), stopping).ConfigureAwait(false))
            {
                // The journal writes again; wait for its next fault.
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The Host is stopping.
        }
    }

    /// <summary>Handles one fault; true when the journal writes again, false when it stays read-only for this process.</summary>
    private async Task<bool> RecoverAsync(JournalException fault, CancellationToken stopping)
    {
        Volatile.Write(ref _status, StatusOf(fault));
        if (!Retried(fault))
        {
            return false;
        }

        await UnloadAsync(stopping).ConfigureAwait(false);
        for (int failed = 0; ; failed++)
        {
            try
            {
                await _writer.ReopenAsync(stopping).ConfigureAwait(false);
            }
            catch (JournalException again) when (Retried(again))
            {
                Volatile.Write(ref _status, StatusOf(again));
                await Task.Delay(Backoff(failed), _time, stopping).ConfigureAwait(false);
                continue;
            }
            catch (JournalException final)
            {
                Volatile.Write(ref _status, StatusOf(final));
                return false;
            }

            await AdvanceAsync(stopping).ConfigureAwait(false);
            Volatile.Write(ref _status, JournalStatus.Writing);
            return true;
        }
    }

    /// <summary>Lets every session go; one that cannot be stopped cleanly does not keep the journal from reopening.</summary>
    private async Task UnloadAsync(CancellationToken stopping)
    {
        try
        {
            await _unloadSessions(stopping).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Whatever a session's end could not finish, the new epoch's recovery makes terminal.
        }
    }

    /// <summary>Tells subscribers of the new epoch's events; a head that cannot be read is told with the next append.</summary>
    private async Task AdvanceAsync(CancellationToken stopping)
    {
        try
        {
            _hub.Advance((await _writer.Reader.GetHeadAsync(stopping).ConfigureAwait(false)).Seq.Value);
        }
        catch (JournalException)
        {
            // The next committed batch advances the hub past these events too.
        }
    }
}
