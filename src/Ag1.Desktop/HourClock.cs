#if DEBUG
namespace Ag1.Desktop;

/// <summary>A debug build's clock that always reads one hour of a Wednesday (<c>AG1S_DESKTOP_START_HOUR</c>), so a picture shows that part of the day.</summary>
internal sealed class HourClock(int hour) : TimeProvider
{
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => new(2026, 12, 9, hour, 30, 0, TimeSpan.Zero);
}
#endif
