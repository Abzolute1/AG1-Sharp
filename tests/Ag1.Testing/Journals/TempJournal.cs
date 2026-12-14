using Ag1.Domain.Errors;
using Ag1.Journal;
using Ag1.Testing.Manifest;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Ag1.Testing.Journals;

/// <summary>
/// A journal in its own temporary directory with a test-owned clock and identifier sequence. Journals used by
/// tests are generated at test time and never committed (design spec §10.4).
/// </summary>
public sealed class TempJournal : IDisposable
{
    private readonly JournalOptions _options = new(HostPid: 4242, HostVersion: "test");
    private bool _damaged;

    // SQLite's log is installed before any test journal is opened, while SQLite can still take it.
    static TempJournal() => _ = SqliteLog.Installed;

    private TempJournal(string directory, long firstId)
    {
        Directory = directory;
        Paths = new JournalPaths(directory);
        Ids = new SequentialIdSource(firstId);
    }

    /// <summary>The journal directory.</summary>
    public string Directory { get; }

    /// <summary>The files of the journal.</summary>
    public JournalPaths Paths { get; }

    /// <summary>The clock; tests advance it explicitly.</summary>
    public FakeTimeProvider Clock { get; } = TestClock.Create();

    /// <summary>The identifier source shared by the journal and the test.</summary>
    public SequentialIdSource Ids { get; }

    /// <summary>Creates an empty directory for a new journal.</summary>
    /// <param name="firstId">
    /// The first identifier the journal's source hands out. Tests whose identifiers become names shared with the
    /// operating system (AppContainer profiles) pass a value no other running test uses.
    /// </param>
    public static TempJournal Create(long firstId = 1_000) =>
        new(TestManifest.CreateFolder("ag1s-journal-"), firstId);

    /// <summary>Opens the writer the way production does.</summary>
    public Task<JournalWriter> OpenWriterAsync() =>
        SqliteJournal.OpenWriterAsync(Directory, _options, Clock, Ids, TestContext.Current.CancellationToken);

    /// <summary>
    /// Opens a writer without taking the lock, as if the previous writer's process had died while this test still
    /// holds its object. This is how a stale writer is produced.
    /// </summary>
    public Task<JournalWriter> OpenWriterBypassingLockAsync() =>
        new JournalTestOptions { BypassLock = true }.OpenWriterAsync(Directory, _options, Clock, Ids, TestContext.Current.CancellationToken);

    /// <summary>Opens a writer whose recovery transaction fails just before it commits.</summary>
    public Task<JournalWriter> OpenWriterFailingInRecoveryAsync(Exception failure) =>
        new JournalTestOptions { BeforeRecoveryCommit = () => throw failure }.OpenWriterAsync(Directory, _options, Clock, Ids, TestContext.Current.CancellationToken);

    /// <summary>Opens a writer that calls <paramref name="beforeApply"/> before each projection rule runs (audit J4).</summary>
    public Task<JournalWriter> OpenWriterAsync(Action<Contracts.Events.EventPayload> beforeApply) =>
        new JournalTestOptions { BeforeApply = beforeApply }.OpenWriterAsync(Directory, _options, Clock, Ids, TestContext.Current.CancellationToken);

    /// <summary>Holds the journal and serves it read-only, as a Host does after <paramref name="reason"/> refused its writer (audit J1).</summary>
    public Task<JournalWriter> OpenReadOnlyAsync(JournalException reason) =>
        SqliteJournal.OpenReadOnlyAsync(Directory, _options, Clock, Ids, reason, TestContext.Current.CancellationToken);

    /// <summary>Opens a read-only view.</summary>
    public JournalReader OpenReader() => SqliteJournal.OpenReader(Directory);

    /// <summary>
    /// Verifies the whole journal. A journal that cannot be read throws as the journal does, with the same code, and the
    /// message adds what SQLite logged for this directory: which file and which Win32 error (SQLITE_IOERR_TRUNCATE after a
    /// kill was seen here too, on 2026-11-18).
    /// </summary>
    public JournalVerification Verify()
    {
        try
        {
            return SqliteJournal.Verify(Directory, TestContext.Current.CancellationToken);
        }
        catch (JournalException error)
        {
            throw new JournalException(error.Code, $"{error.Message} {SqliteLog.For(Directory)}", error);
        }
    }

    /// <summary>
    /// Declares that the test is about to damage this journal on purpose (flipped bytes, edited rows, foreign
    /// files). What the test produced up to here must pass full verification now (design spec AC-1.10: every
    /// journal the tests produce verifies); after the damage it is not expected to.
    /// </summary>
    public void MarkDamaged()
    {
        if (!_damaged && File.Exists(Paths.Database))
        {
            RequireValid();
        }

        _damaged = true;
    }

    /// <summary>
    /// Ends the test's use of the journal. Every journal a test produced must pass full verification here
    /// (design spec AC-1.10); one the test damaged on purpose was verified just before the damage. Then the
    /// directory is deleted.
    /// </summary>
    public void Dispose()
    {
        try
        {
            if (!_damaged && File.Exists(Paths.Database))
            {
                RequireValid();
            }
        }
        finally
        {
            DeleteDirectory();
        }
    }

    private void RequireValid()
    {
        JournalVerification verification;
        try
        {
            verification = SqliteJournal.Verify(Directory, CancellationToken.None);
        }
        catch (JournalException error)
        {
            // Still a failure of the test; SQLite's log says what the codes do not (which file, which Win32 error).
            throw new InvalidOperationException($"the journal this test produced could not be verified: {error.Message} {SqliteLog.For(Directory)}", error);
        }

        if (!verification.IsValid)
        {
            throw new InvalidOperationException(
                $"the journal this test produced does not verify: {verification.FailureCode} at {verification.FirstBadSeq}: {verification.Detail} {SqliteLog.For(Directory)}");
        }
    }

    /// <summary>Deletes the directory. A file still held open is left for the operating system's temp cleanup.</summary>
    private void DeleteDirectory()
    {
        try
        {
            TestManifest.DeleteFolder(Directory);
        }
        catch (IOException)
        {
            // A test that deliberately leaves a writer open cannot delete its files; nothing depends on it.
        }
        catch (UnauthorizedAccessException)
        {
            // As above.
        }
    }
}
