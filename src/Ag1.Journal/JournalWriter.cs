using System.Threading.Channels;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Recovery;
using Ag1.Domain.Secrets;
using Ag1.Journal.Blobs;
using Ag1.Journal.Storage;
using Ag1.Journal.Writing;

namespace Ag1.Journal;

/// <summary>
/// The single writer of a journal (design spec CO-1, §7.3.2). Callers on any thread queue batches; one journal
/// task drains the queue, groups up to 64 requests into a transaction and acknowledges each only after the commit.
/// A fencing or storage failure faults the writer's epoch for good, and its <see cref="Reader"/> goes on answering;
/// after a storage failure the process may <see cref="ReopenAsync"/> on a new epoch, which fences the failed one (audit
/// J4). A writer opened <see cref="SqliteJournal.OpenReadOnlyAsync">read-only</see> holds the journal and only reads.
/// </summary>
public sealed class JournalWriter : IJournalWriter, ISecretCipherStore
{
    private const int QueueCapacity = 1024;
    private const int MaxRequestsPerTransaction = 64;

    private readonly Channel<WriterRequest> _requests = Channel.CreateBounded<WriterRequest>(
        new BoundedChannelOptions(QueueCapacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

    private readonly JournalPaths _paths;
    private readonly JournalOptions _options;
    private readonly TimeProvider _time;
    private readonly IIdSource _ids;
    private readonly WriterSeams _seams;
    private readonly IDisposable? _lock;
    private readonly TaskReadConnection _reads;
    private readonly Task _loop;
    private WriterCore? _core;
    private Opened _opened;
    private JournalException? _fault;
    private TaskCompletionSource _faultSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _generation;
    private int _disposed;

    private JournalWriter(JournalPaths paths, JournalOptions options, TimeProvider time, IIdSource ids, WriterSeams seams, IDisposable? journalLock, WriterCore? core, JournalException? fault)
    {
        _paths = paths;
        _options = options;
        _time = time;
        _ids = ids;
        _seams = seams;
        _lock = journalLock;
        _core = core;
        _opened = new Opened(core?.Epoch ?? default, core?.Recovery ?? default);
        Upgrade = core?.Upgrade;
        _reads = new TaskReadConnection(paths);
        Blobs = new FileBlobStore(paths, this, ids);
        Reader = new JournalReader(this);
        if (fault is not null)
        {
            SetFault(fault);
        }

        _loop = Task.Run(RunAsync);
    }

    /// <summary>The epoch this writer writes in: the one it opened last, or, read-only, the journal's.</summary>
    public Epoch Epoch => Volatile.Read(ref _opened).Epoch;

    /// <summary>What recovery made terminal when this writer opened its current epoch.</summary>
    public RecoveryCounts Recovery => Volatile.Read(ref _opened).Recovery;

    /// <summary>The upgrade of the journal's schema this writer made when it first opened, with the copy taken before it; null when it made none.</summary>
    public JournalUpgrade? Upgrade { get; }

    /// <summary>
    /// Why this writer writes nothing, or null while it writes: the storage failure or fencing that latched its epoch, or,
    /// <see cref="ErrorCodes.JournalReadOnly"/>, the integrity failure that keeps the journal read-only. Every write is
    /// refused with this code and message.
    /// </summary>
    public JournalException? Fault => Volatile.Read(ref _fault);

    /// <summary>The content-addressed blob store that lives beside this journal.</summary>
    public IBlobStore Blobs { get; }

    /// <summary>
    /// The reader of the process that holds this writer (design spec CO-6, P1.4 item 8, revision 11). Each query
    /// is queued like a write and runs on the journal task, on a read-only connection the task owns, once the write
    /// batch it was taken with has committed: a read queued after a write sees it. It goes on answering after the
    /// writer has faulted or been fenced, and it closes with the writer; disposing it does nothing.
    /// </summary>
    public JournalReader Reader { get; }

    /// <inheritdoc />
    public async ValueTask<AppendReceipt> AppendAsync(AppendBatch batch, CancellationToken cancellationToken)
    {
        var request = new AppendRequest(batch);
        await EnqueueAsync(request, cancellationToken).ConfigureAwait(false);
        return await request.Completion.Task.ConfigureAwait(false);
    }

    /// <summary>Completes with <see cref="Fault"/> once this writer stops writing; at once when it has stopped already.</summary>
    public async Task<JournalException> WaitForFaultAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            TaskCompletionSource signal = Volatile.Read(ref _faultSignal);
            if (Volatile.Read(ref _fault) is { } fault)
            {
                return fault;
            }

            await signal.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Opens the next epoch of a writer whose storage failed (audit J4): after every request queued before it has been
    /// answered, the failed epoch's connection is let go, and the journal is opened again as a new writer would open it,
    /// with its checks and its recovery transaction, which fences the failed epoch and makes its unfinished work terminal.
    /// A write queued for the failed epoch is failed, never written in the new one. Reads go on throughout.
    /// </summary>
    /// <returns>What the new epoch's recovery made terminal; the current epoch's when the writer had not faulted.</returns>
    /// <exception cref="JournalException">
    /// <see cref="ErrorCodes.JournalFenced"/>: another writer took the journal, which is never taken back; or why the
    /// journal could not be opened again, which is then the writer's <see cref="Fault"/> (an integrity failure as
    /// <see cref="ErrorCodes.JournalReadOnly"/>).
    /// </exception>
    public async Task<RecoveryCounts> ReopenAsync(CancellationToken cancellationToken)
    {
        var request = new ReopenRequest();
        await QueueAsync(request, cancellationToken).ConfigureAwait(false);
        return await request.Completion.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// Shuts the writer down cleanly: queued batches are processed, <c>journal.epoch_closed</c> is appended, the
    /// WAL is checkpointed and the lock is released. A faulted, fenced or read-only writer writes nothing.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _requests.Writer.TryComplete();
        await _loop.ConfigureAwait(false);
    }

    internal static Task<JournalWriter> OpenAsync(
        JournalPaths paths,
        JournalOptions options,
        TimeProvider time,
        IIdSource ids,
        WriterSeams seams,
        CancellationToken cancellationToken) =>
        Task.Run(
            () =>
            {
                IDisposable? held = seams.Lock.Acquire(paths, options.HostPid);
                try
                {
                    WriterCore core = WriterCore.Open(paths, options, time, ids, seams, sweepStaging: true);
                    return new JournalWriter(paths, options, time, ids, seams, held, core, fault: null);
                }
                catch
                {
                    held?.Dispose();
                    throw;
                }
            },
            cancellationToken);

    internal static async Task<JournalWriter> OpenReadOnlyAsync(
        JournalPaths paths,
        JournalOptions options,
        TimeProvider time,
        IIdSource ids,
        WriterSeams seams,
        JournalException reason,
        CancellationToken cancellationToken)
    {
        IDisposable? held = seams.Lock.Acquire(paths, options.HostPid);
        var writer = new JournalWriter(paths, options, time, ids, seams, held, core: null, WriterFaults.ReadOnly(reason, paths));
        try
        {
            Epoch epoch = (await writer.Reader.GetHeadAsync(cancellationToken).ConfigureAwait(false)).Epoch;
            Volatile.Write(ref writer._opened, new Opened(epoch, default));
        }
        catch (Exception error) when (error is JournalException or FormatException or OverflowException)
        {
            // The head itself cannot be read: the writer still answers, with epoch 0, and every read says why it fails.
        }

        return writer;
    }

    internal async ValueTask<bool> IndexBlobAsync(Sha256Digest digest, long size, CancellationToken cancellationToken)
    {
        var request = new BlobIndexRequest(digest, size);
        await EnqueueAsync(request, cancellationToken).ConfigureAwait(false);
        return await request.Completion.Task.ConfigureAwait(false);
    }

    /// <inheritdoc />
    EventId ISecretCipherStore.NewChangeId() => EventId.New(_ids);

    /// <inheritdoc />
    async ValueTask ISecretCipherStore.CommitAsync(SecretChange change, ReadOnlyMemory<byte>? ciphertext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (change.Fingerprint is null && ciphertext is not null)
        {
            throw new ArgumentException("A deletion cannot store a value.", nameof(ciphertext));
        }

        var request = new SecretRequest(change, ciphertext?.ToArray());
        await EnqueueAsync(request, cancellationToken).ConfigureAwait(false);
        await request.Completion.Task.ConfigureAwait(false);
    }

    /// <inheritdoc />
    ValueTask<SecretChange?> ISecretCipherStore.LastChangeAsync(CancellationToken cancellationToken) =>
        // This decision changes Credential Manager. A faulted journal may still serve history,
        // but cannot authorize publishing or retiring a credential.
        Fault is { } fault ? ValueTask.FromException<SecretChange?>(fault) : ReadAsync(SecretTable.LastChange, cancellationToken);

    /// <inheritdoc />
    ValueTask<byte[]?> ISecretCipherStore.FindAsync(string kind, string name, CancellationToken cancellationToken) =>
        ReadAsync(tables => tables.Secrets.Find(kind, name), cancellationToken);

    /// <summary>The indexed size of a blob, or null when it is not indexed: a read, answered by a faulted writer too (audit J5).</summary>
    internal ValueTask<long?> FindBlobSizeAsync(Sha256Digest digest, CancellationToken cancellationToken) =>
        ReadAsync(tables => tables.Blobs.FindSize(digest), cancellationToken);

    /// <summary>Queues a query of <see cref="Reader"/> for the journal task. A faulted writer still answers it.</summary>
    internal async ValueTask<T> ReadAsync<T>(Func<JournalTables, T> query, CancellationToken cancellationToken)
    {
        var request = new QueryRequest<T>(query, cancellationToken);
        await QueueAsync(request, cancellationToken).ConfigureAwait(false);
        return await request.Completion.Task.ConfigureAwait(false);
    }

    /// <summary>Queues a request that writes. A writer that writes nothing refuses it at once.</summary>
    private async ValueTask EnqueueAsync(WriterRequest request, CancellationToken cancellationToken)
    {
        // The generation is read before the fault: a request that saw no fault belongs to the epoch of that generation.
        request.Generation = Volatile.Read(ref _generation);
        if (Volatile.Read(ref _fault) is { } fault)
        {
            throw new JournalException(fault.Code, fault.Message, fault);
        }

        await QueueAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Queues a request. Cancellation is honoured until the request is queued; a queued request always resolves.</summary>
    private async ValueTask QueueAsync(WriterRequest request, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        try
        {
            await _requests.Writer.WriteAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException error)
        {
            throw new ObjectDisposedException("The journal writer has been disposed.", error);
        }
    }

    private void SetFault(JournalException fault)
    {
        Volatile.Write(ref _fault, fault);
        Volatile.Read(ref _faultSignal).TrySetResult();
    }

    private async Task RunAsync()
    {
        var writes = new List<WriterRequest>(MaxRequestsPerTransaction);
        var reads = new List<ReadRequest>(MaxRequestsPerTransaction);
        try
        {
            while (await _requests.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                writes.Clear();
                reads.Clear();
                ReopenRequest? reopen = null;
                while (reopen is null && writes.Count + reads.Count < MaxRequestsPerTransaction && _requests.Reader.TryRead(out WriterRequest? request))
                {
                    switch (request)
                    {
                        case ReadRequest read:
                            reads.Add(read);
                            break;
                        case ReopenRequest next:
                            reopen = next;
                            break;
                        default:
                            writes.Add(request);
                            break;
                    }
                }

                if (writes.Count > 0)
                {
                    Write(writes);
                }

                // After the commit, so a read sees every write queued before it (CO-6, revision 11).
                foreach (ReadRequest read in reads)
                {
                    _reads.Run(read);
                }

                if (reopen is not null)
                {
                    Reopen(reopen);
                }
            }
        }
        finally
        {
            // The read connection closes first: the writer's close, as the last connection, removes the write-ahead log.
            try
            {
                _reads.Close();
                _core?.Close();
            }
            finally
            {
                _lock?.Dispose();
            }
        }
    }

    /// <summary>Writes one group of requests in one transaction; a request of an earlier generation is failed first.</summary>
    private void Write(List<WriterRequest> writes)
    {
        int generation = _generation;
        foreach (WriterRequest stale in writes.Where(request => request.Generation != generation))
        {
            stale.Fail(WriterFaults.Stale(Epoch));
        }

        writes.RemoveAll(request => request.Generation != generation);
        if (_core is not { } core)
        {
            JournalException fault = Volatile.Read(ref _fault) ?? WriterFaults.NotOpen();
            writes.ForEach(request => request.Fail(new JournalException(fault.Code, fault.Message, fault)));
            return;
        }

        if (writes.Count > 0)
        {
            core.Process(writes);
        }

        if (core.Fault is { } latched && Volatile.Read(ref _fault) is null)
        {
            SetFault(latched);
        }
    }

    /// <summary>Lets the faulted epoch go and opens the next, or answers why it cannot (see <see cref="ReopenAsync"/>).</summary>
    private void Reopen(ReopenRequest request)
    {
        JournalException? fault = Volatile.Read(ref _fault);
        if (fault is null)
        {
            request.Completion.TrySetResult(Recovery);
            return;
        }

        if (fault.Code == ErrorCodes.JournalFenced)
        {
            request.Fail(new JournalException(fault.Code, fault.Message, fault));
            return;
        }

        _reads.Close();
        _core?.Abandon();
        _core = null;
        Volatile.Write(ref _generation, _generation + 1);
        try
        {
            WriterCore core = WriterCore.Open(_paths, _options, _time, _ids, _seams, sweepStaging: false);
            _core = core;
            Volatile.Write(ref _opened, new Opened(core.Epoch, core.Recovery));
            Volatile.Write(ref _faultSignal, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            Volatile.Write(ref _fault, null);
            request.Completion.TrySetResult(core.Recovery);
        }
        catch (Exception error) when (Refuse(request, error))
        {
            // The writer stays faulted with the new reason; its reads go on.
        }
    }

    /// <summary>Makes why a reopen failed the writer's fault and the request's answer; true, so the caller's filter takes it.</summary>
    private bool Refuse(ReopenRequest request, Exception error)
    {
        JournalException fault = WriterFaults.ReadOnly(error as JournalException ?? WriterFaults.NotReopened(error), _paths);
        Volatile.Write(ref _fault, fault);
        request.Fail(new JournalException(fault.Code, fault.Message, fault));
        return true;
    }

    /// <summary>The epoch a writer opened and what its recovery made terminal, swapped as one.</summary>
    private sealed record Opened(Epoch Epoch, RecoveryCounts Recovery);
}
