namespace Ag1.Testing;

/// <summary>
/// A clock whose wall time stands still at one instant, while its timers and timestamps run as the system's do (AC-6.04, plan
/// revision 96). A real Host on it writes the same times into its journal on every run that is given the same instant, and still
/// waits, times out and paces as it does on the system clock. A run that a window watches takes an instant close to now, so that
/// what the window counts down from (an approval's expiry) is as near as it would be.
/// </summary>
/// <param name="at">The instant the wall clock shows.</param>
public sealed class FixedWallClock(DateTimeOffset at) : TimeProvider
{
    /// <summary>A clock standing at <see cref="TestClock.Start"/>.</summary>
    public FixedWallClock()
        : this(TestClock.Start)
    {
    }

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => at;
}
