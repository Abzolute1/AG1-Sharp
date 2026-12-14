namespace Ag1.Host.Metering;

/// <summary><c>usage-limits.json</c>: the owner's spend limits, in picos of <see cref="Currency"/>; null for no limit.</summary>
/// <param name="Version">1.</param>
/// <param name="Currency">The currency of the limits: <c>USD</c>.</param>
/// <param name="SessionPicos">The most one session, its subagents included, may spend.</param>
/// <param name="DayPicos">The most every session together may spend in one day.</param>
internal sealed record UsageLimitsFile(int Version, string Currency, long? SessionPicos = null, long? DayPicos = null);
