namespace Ag1.Journal.Storage;

/// <summary>The writer lock the product uses: <c>journal.lock</c>, held open with no sharing (<see cref="JournalLock"/>).</summary>
internal sealed class FileJournalLock : IJournalLock
{
    private FileJournalLock()
    {
    }

    /// <summary>The one instance; it holds no state.</summary>
    public static FileJournalLock Instance { get; } = new();

    /// <inheritdoc />
    public IDisposable? Acquire(JournalPaths paths, int hostPid) => JournalLock.Acquire(paths, hostPid);
}
