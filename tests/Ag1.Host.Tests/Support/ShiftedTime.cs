namespace Ag1.Host.Tests.Support;

/// <summary>
/// The real clock, moved forward by an amount a test chooses. Timers run in real time: only what the Host reads
/// as "now" changes, which is what decides whether something has expired.
/// </summary>
internal sealed class ShiftedTime : TimeProvider
{
    private long _shiftTicks;

    public void Advance(TimeSpan by) => Interlocked.Add(ref _shiftTicks, by.Ticks);

    public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref _shiftTicks));
}
