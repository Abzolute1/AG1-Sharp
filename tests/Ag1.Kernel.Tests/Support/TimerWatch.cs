using Microsoft.Extensions.Time.Testing;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// The bench's fake clock, telling a test each timer that is set and for how long, in order, so that the test moves the
/// clock only once the wait it means to end is waiting, and fails at once when another wait or none comes.
/// </summary>
internal sealed class TimerWatch(FakeTimeProvider clock) : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<TimeSpan> _set = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _taken;

    /// <summary>The due time of every timer set so far, in order.</summary>
    public IReadOnlyList<TimeSpan> Set
    {
        get
        {
            lock (_gate)
            {
                return [.. _set];
            }
        }
    }

    public override DateTimeOffset GetUtcNow() => clock.GetUtcNow();

    public override long GetTimestamp() => clock.GetTimestamp();

    public override long TimestampFrequency => clock.TimestampFrequency;

    public override TimeZoneInfo LocalTimeZone => clock.LocalTimeZone;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ITimer timer = clock.CreateTimer(callback, state, dueTime, period);
        lock (_gate)
        {
            _set.Add(dueTime);
            _changed.TrySetResult();
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        return timer;
    }

    /// <summary>
    /// The due time of the next timer set, the first not returned before, or null when <paramref name="until"/>, what was to
    /// set it, ends without one: none will come then. A timer is set before the code that sets it can end, so this is
    /// race-free, and a test never waits for ever on a timer that is not coming.
    /// </summary>
    public async Task<TimeSpan?> NextOrNoneAsync(Task until)
    {
        while (true)
        {
            Task changed;
            lock (_gate)
            {
                if (_taken < _set.Count)
                {
                    return _set[_taken++];
                }

                changed = _changed.Task;
            }

            if (await Task.WhenAny(changed, until).WaitAsync(TestContext.Current.CancellationToken) == until)
            {
                lock (_gate)
                {
                    return _taken < _set.Count ? _set[_taken++] : null;
                }
            }
        }
    }
}
