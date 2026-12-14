namespace Ag1.Cli.Commands;

/// <summary>A run's timeline (2026-12-10): what <c>ag1s session timeline</c> prints, and its <c>--json</c> document.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="FirstUtc">The time of its first entry's event; null with none.</param>
/// <param name="LastUtc">The time of its last entry's event; null with none.</param>
/// <param name="Entries">The entries, in journal order.</param>
/// <param name="Totals">What the entries add up to.</param>
internal sealed record TimelineBody(string SessionId, DateTimeOffset? FirstUtc, DateTimeOffset? LastUtc, IReadOnlyList<TimelineEntryBody> Entries, TimelineTotalsBody Totals);
