using Ag1.Domain.Errors;
using Ag1.Domain.Ids;

namespace Ag1.Host.Metering;

/// <summary>
/// Coordinate a Host's paid calls until their usage is recorded. Hold enough room for each
/// in-flight call, without adding estimates to the journal or preventing unrelated sessions
/// from working. If one call alone could cross a limit it goes alone, in keeping with the
/// rule that a recorded cost reaching the limit stops the next call.
/// </summary>
internal sealed class SpendReservations
{
    private readonly Lock _gate = new();
    private readonly HashSet<Claim> _active = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async ValueTask<IDisposable?> EnterAsync(long picos, Func<CancellationToken, ValueTask<RemainingSpend>> read, Func<Task, CancellationToken, Task>? waitForRoom, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Task changed;
            lock (_gate)
            {
                changed = _changed.Task;
            }

            // No lock across a journal read. A concurrent settlement or change of limits
            // invalidates that read. New claims are visible in _active under the lock below.
            RemainingSpend left = await read(cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (changed.IsCompleted)
                {
                    continue;
                }

                if (left.Refusal is { } reason)
                {
                    throw new Ag1Exception(ErrorCodes.SpendLimitReached, reason);
                }

                if (picos <= 0 || (left.Session is null && left.Day is null))
                {
                    return null;
                }

                if (Fits(left, picos))
                {
                    var claim = new Claim(this, left.Root, picos);
                    _active.Add(claim);
                    return claim;
                }
            }

            Task wait = waitForRoom is null ? changed.WaitAsync(cancellationToken) : waitForRoom(changed, cancellationToken);
            await wait.ConfigureAwait(false);
        }
    }

    /// <summary>Recheck waiters when the owner raises, lowers or removes a limit.</summary>
    public void LimitsChanged()
    {
        lock (_gate)
        {
            Signal();
        }
    }

    private bool Fits(RemainingSpend left, long picos)
    {
        decimal day = 0;
        decimal session = 0;
        foreach (Claim claim in _active)
        {
            day += claim.Picos;
            // A call made under a daily limit alone may have started before a session limit was added.
            if (claim.Root is null || claim.Root == left.Root)
            {
                session += claim.Picos;
            }
        }

        return (left.Session is null || session == 0 || session + picos <= left.Session.Value)
            && (left.Day is null || day == 0 || day + picos <= left.Day.Value);
    }

    private void Release(Claim claim)
    {
        lock (_gate)
        {
            if (_active.Remove(claim))
            {
                Signal();
            }
        }
    }

    private void Signal()
    {
        _changed.SetResult();
        _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Claim(SpendReservations owner, SessionId? root, long picos) : IDisposable
    {
        public SessionId? Root => root;
        public long Picos => picos;

        public void Dispose() => owner.Release(this);
    }
}
