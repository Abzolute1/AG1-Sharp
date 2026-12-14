using Microsoft.Extensions.Time.Testing;

namespace Ag1.Security.Windows.Tests.Support;

/// <summary>
/// A fake clock that tells a test each timer set on it, in order, so the test moves the clock only once the wait it means to end
/// is waiting, and learns at once when the code under test ended without setting another.
/// </summary>
internal sealed class WatchedClock(FakeTimeProvider clock) : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<TimeSpan> _set = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _taken;

    public FakeTimeProvider Clock => clock;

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

    /// <summary>The due time of the next timer set, or null when <paramref name="until"/> ends without setting one.</summary>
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
