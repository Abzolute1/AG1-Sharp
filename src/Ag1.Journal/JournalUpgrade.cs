namespace Ag1.Journal;

/// <summary>
/// The upgrade of the journal's schema a writer made when it opened (2026-12-11): from which version to which, and the copy of the
/// database taken before it (audit J9), so that the Host's log names them.
/// </summary>
/// <param name="FromVersion">The schema version the file had.</param>
/// <param name="ToVersion">The schema version it has now, this build's.</param>
/// <param name="BackupPath">The copy of the file as it was before the upgrade.</param>
public sealed record JournalUpgrade(int FromVersion, int ToVersion, string BackupPath);
