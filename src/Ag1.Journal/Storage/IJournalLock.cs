namespace Ag1.Journal.Storage;

/// <summary>
/// How a writer holds its journal (design spec §7.4 step 1; AC-1.24, revision 11). The product uses
/// <see cref="FileJournalLock"/>; a test of fencing provides one that holds nothing, so that a second writer can open
/// beside a first that is still alive, as after a crash.
/// </summary>
internal interface IJournalLock
{
    /// <summary>Takes the journal for one writer. Disposing the result releases it; null when nothing is held.</summary>
    /// <exception cref="Ag1.Domain.Errors.JournalException"><c>JournalLocked</c>: another writer holds the journal.</exception>
    IDisposable? Acquire(JournalPaths paths, int hostPid);
}
