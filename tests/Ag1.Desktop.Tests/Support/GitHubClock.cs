namespace Ag1.Desktop.Tests.Support;

/// <summary>A clock for Settings → GitHub's tests: a fixed time, and Coordinated Universal Time as the local zone, whatever this PC's is.</summary>
internal sealed class GitHubClock(DateTimeOffset now) : TimeProvider
{
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => now;
}
