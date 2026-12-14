using Ag1.Contracts.Events;
using Ag1.Journal;
using Ag1.Journal.Storage;
using Ag1.Journal.Writing;

namespace Ag1.Testing.Journals;

/// <summary>
/// Switches that exist only so tests can provoke situations a healthy process never creates: a second writer on a
/// journal whose first writer is still alive, a failure in the middle of recovery (design spec AC-1.15, AC-1.16,
/// AC-1.24, revision 11), and a projection rule or the storage failing in the middle of a request (audit J4). They live
/// with the tests; the journal knows only its three seams, which these build.
/// </summary>
public sealed class JournalTestOptions
{
    /// <summary>Hold no lock, which lets a second writer open and fence the first.</summary>
    public bool BypassLock { get; init; }

    /// <summary>Invoked inside the recovery transaction, immediately before it commits; a throw aborts recovery.</summary>
    public Action? BeforeRecoveryCommit { get; init; }

    /// <summary>Invoked inside the append transaction before each event's projection rule runs; a throw is the rule's.</summary>
    public Action<EventPayload>? BeforeApply { get; init; }

    /// <summary>
    /// Opens the writer of the journal in <paramref name="directory"/> with these switches, as a writer of its own: with
    /// <see cref="BypassLock"/>, a test takes over the journal of a Host that is still alive, as the next Host does after a kill.
    /// </summary>
    public Task<JournalWriter> OpenWriterAsync(string directory, TimeProvider time, Domain.Ports.IIdSource ids, CancellationToken cancellationToken) =>
        OpenWriterAsync(directory, new JournalOptions(HostPid: 4243, HostVersion: "test-takeover"), time, ids, cancellationToken);

    /// <summary>Opens the writer of the journal in <paramref name="directory"/> with these switches.</summary>
    internal Task<JournalWriter> OpenWriterAsync(string directory, JournalOptions options, TimeProvider time, Domain.Ports.IIdSource ids, CancellationToken cancellationToken) =>
        SqliteJournal.OpenWriterAsync(
            directory,
            options,
            time,
            ids,
            new WriterSeams(
                BypassLock ? new NoLock() : FileJournalLock.Instance,
                BeforeRecoveryCommit is { } before ? new Observer(before) : null,
                BeforeApply is { } applying ? new ApplyObserver(applying) : null),
            cancellationToken);

    /// <summary>A lock that holds nothing.</summary>
    private sealed class NoLock : IJournalLock
    {
        public IDisposable? Acquire(JournalPaths paths, int hostPid) => null;
    }

    /// <summary>Calls the test's action before recovery commits.</summary>
    private sealed class Observer(Action before) : IRecoveryObserver
    {
        public void BeforeCommit() => before();
    }

    /// <summary>Calls the test's action before each projection rule.</summary>
    private sealed class ApplyObserver(Action<EventPayload> applying) : IAppendObserver
    {
        public void Applying(EventPayload payload) => applying(payload);
    }
}
