namespace Ag1.Domain.Providers.Pricing;

/// <summary>Hours of a day, in UTC, from <paramref name="StartHour"/> up to but not including <paramref name="EndHour"/>.</summary>
/// <param name="StartHour">The first hour, 0 to 23.</param>
/// <param name="EndHour">The hour it ends at, 1 to 24, after the first.</param>
public sealed record PeakHours(int StartHour, int EndHour)
{
    /// <summary>Whether <paramref name="at"/> falls in these hours.</summary>
    public bool Holds(DateTimeOffset at) => at.UtcDateTime.Hour >= StartHour && at.UtcDateTime.Hour < EndHour;
}
