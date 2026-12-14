namespace Ag1.Host.Sessions;

/// <summary>The content of <c>journal-retention.json</c> (audit 2026-12-02, J6).</summary>
/// <param name="Version">1.</param>
/// <param name="KeepDays">Days a closed session is kept after its last event; null keeps everything, the default.</param>
internal sealed record RetentionFile(int Version, int? KeepDays = null);
