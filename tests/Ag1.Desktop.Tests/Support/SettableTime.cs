namespace Ag1.Desktop.Tests.Support;

/// <summary>A wall clock the test moves by hand; nothing waits on it.</summary>
internal sealed class SettableTime(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
