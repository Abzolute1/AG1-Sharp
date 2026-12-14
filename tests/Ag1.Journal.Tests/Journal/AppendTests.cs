using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Journal.Writing;
using Ag1.Testing;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Journal;

public sealed class AppendTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Opening_an_empty_directory_creates_epoch_one_with_its_two_journal_events()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        await using JournalReader reader = journal.OpenReader();

        IReadOnlyList<JournalEvent> events = await reader.ReadAsync(new Seq(1), 10, Ct);
        JournalHead head = await reader.GetHeadAsync(Ct);

        Assert.Equal(new Epoch(1), writer.Epoch);
        Assert.Equal(default, writer.Recovery);
        Assert.Equal([EventTypes.JournalEpochOpened, EventTypes.JournalRecoveryCompleted], events.Select(static e => e.Type), StringComparer.Ordinal);
        Assert.All(events, static e => Assert.Equal(StreamId.Journal, e.Stream));
        Assert.Equal([1L, 2L], events.Select(static e => e.StreamSeq));
        Assert.Equal(Sha256Digest.Zero, events[0].PrevHash);
        Assert.Equal(events[0].Hash, events[1].PrevHash);
        Assert.Equal(new JournalHead(new Seq(2), events[1].Hash, new Epoch(1)), head);
        Assert.Equal(journal.Clock.GetUtcNow(), events[0].OccurredUtc);
    }

    [Fact]
    public async Task A_batch_commits_whole_or_not_at_all()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        OperationId first = OperationId.New(journal.Ids);
        OperationId second = OperationId.New(journal.Ids);
        var key = Sha256Digest.Compute("k"u8);

        // The second event is illegal (an operation cannot succeed before it starts), so the first must not survive either.
        await JournalAssert.RejectedAsync(journal, ErrorCodes.IllegalTransition, () => session.AppendAsync(
            new OpProposed(first, "tool", key, SessionScript.DefaultAction),
            new OpSucceeded(first, Sha256Digest.Zero, EffectCertainty.None)));

        await using JournalReader reader = journal.OpenReader();
        Assert.Null(await reader.FindOperationAsync(first, Ct));
        Assert.Equal(new StreamVersion(1), await reader.GetStreamVersionAsync(session.Stream, Ct));

        // The same key is still free, which proves the rolled-back proposal left no trace.
        AppendReceipt receipt = await session.AppendAsync(new OpProposed(second, "tool", key, SessionScript.DefaultAction));
        Assert.False(receipt.WasReplay);
        Assert.Equal(new StreamVersion(2), receipt.NewVersion);
        JournalAssert.Valid(journal);
    }

    [Fact]
    public async Task Sequence_numbers_are_gap_free_globally_and_per_stream()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript a = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        SessionScript b = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        for (int i = 0; i < 5; i++)
        {
            AppendReceipt receipt = await a.AppendAsync(new SessionWorkspaceMutated(), new SessionWorkspaceMutated());
            Assert.Equal(receipt.FirstSeq.Value + 1, receipt.LastSeq.Value);
            await b.AppendAsync(new SessionWorkspaceMutated());
        }

        await using JournalReader reader = journal.OpenReader();
        IReadOnlyList<JournalEvent> all = await reader.ReadAsync(new Seq(1), 100, Ct);
        IReadOnlyList<JournalEvent> streamA = await reader.ReadStreamAsync(a.Stream, StreamVersion.Empty, 100, Ct);
        IReadOnlyList<JournalEvent> streamB = await reader.ReadStreamAsync(b.Stream, StreamVersion.Empty, 100, Ct);

        Assert.Equal(Enumerable.Range(1, all.Count).Select(static i => (long)i), all.Select(static e => e.Seq.Value));
        Assert.Equal(Enumerable.Range(1, 11).Select(static i => (long)i), streamA.Select(static e => e.StreamSeq));
        Assert.Equal(Enumerable.Range(1, 6).Select(static i => (long)i), streamB.Select(static e => e.StreamSeq));
        Assert.Equal(new StreamVersion(11), a.Version);
        for (int i = 1; i < all.Count; i++)
        {
            Assert.Equal(all[i - 1].Hash, all[i].PrevHash);
        }

        JournalAssert.Valid(journal);
    }

    [Fact]
    public async Task A_wrong_expected_version_fails_only_that_request_within_one_transaction()
    {
        using TempJournal journal = TempJournal.Create();
        var sessionId = SessionId.New(journal.Ids);
        StreamId stream = StreamId.ForSession(sessionId);
        NewEvent[] Events(EventPayload payload) => [EventRegistry.CreateEvent(EventId.New(journal.Ids), payload)];
        var policy = new Ag1.Domain.Authority.PolicyRevision(Sha256Digest.Compute("policy"u8));

        // Drive the journal task's core directly so that the three requests are provably one transaction.
        WriterCore core = WriterCore.Open(journal.Paths, new JournalOptions(1, "test"), journal.Clock, journal.Ids, WriterSeams.Product, sweepStaging: true);
        var create = new AppendRequest(new AppendBatch(stream, StreamVersion.Empty, Events(new SessionCreated(WorkspaceId.New(journal.Ids), policy))));
        var good = new AppendRequest(new AppendBatch(stream, new StreamVersion(1), Events(new SessionWorkspaceMutated())));
        var stale = new AppendRequest(new AppendBatch(stream, new StreamVersion(1), Events(new SessionWorkspaceMutated())));
        var alsoGood = new AppendRequest(new AppendBatch(stream, new StreamVersion(2), Events(new SessionWorkspaceMutated())));
        try
        {
            core.Process([create]);
            core.Process([good, stale, alsoGood]);
        }
        finally
        {
            core.Close();
        }

        AppendReceipt first = await good.Completion.Task;
        AppendReceipt third = await alsoGood.Completion.Task;
        JournalException conflict = await Assert.ThrowsAsync<JournalException>(() => stale.Completion.Task);

        Assert.Equal(ErrorCodes.ConcurrencyConflict, conflict.Code);
        Assert.Equal(ErrorClass.Conflict, conflict.Class);
        Assert.Equal(new StreamVersion(2), first.NewVersion);
        Assert.Equal(new StreamVersion(3), third.NewVersion);
        Assert.Equal(first.LastSeq.Value + 1, third.FirstSeq.Value);
        await create.Completion.Task;
        await using JournalReader reader = journal.OpenReader();
        Assert.Equal(2, (await reader.FindSessionAsync(sessionId, Ct))!.WorkspaceMutationSeq);
        JournalAssert.Valid(journal);
    }

    [Fact]
    public async Task An_acknowledged_event_is_already_readable_from_a_second_connection()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        await using JournalReader reader = journal.OpenReader();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);

        for (int i = 0; i < 200; i++)
        {
            AppendReceipt receipt = await session.AppendAsync(new SessionWorkspaceMutated());

            IReadOnlyList<JournalEvent> read = await reader.ReadAsync(receipt.LastSeq, 1, Ct);

            Assert.Single(read);
            Assert.Equal(receipt.LastSeq, read[0].Seq);
            Assert.Equal(receipt.LastSeq, (await reader.GetHeadAsync(Ct)).Seq);
        }
    }

    [Fact]
    public async Task Events_carry_the_writers_epoch_clock_and_the_callers_ids()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        journal.Clock.Advance(TimeSpan.FromSeconds(5));
        var id = EventId.New(journal.Ids);
        var cause = EventId.New(journal.Ids);
        NewEvent offered = EventRegistry.CreateEvent(id, new SessionWorkspaceMutated()) with { CausationId = cause, CorrelationId = "turn-7" };

        AppendReceipt receipt = await writer.AppendAsync(new AppendBatch(session.Stream, session.Version, [offered]), Ct);

        await using JournalReader reader = journal.OpenReader();
        JournalEvent stored = (await reader.ReadAsync(receipt.FirstSeq, 1, Ct))[0];
        Assert.Equal(id, stored.Id);
        Assert.Equal(cause, stored.CausationId);
        Assert.Equal("turn-7", stored.CorrelationId);
        Assert.Equal(writer.Epoch, stored.Epoch);
        Assert.Equal(journal.Clock.GetUtcNow(), stored.OccurredUtc);
        Assert.Equal(EventTypes.SessionWorkspaceMutated, stored.Type);
        Assert.Equal(1, stored.SchemaVersion);
        Assert.Equal("{}", Encoding.UTF8.GetString(stored.Payload.Span));
        Assert.Equal(Sha256Digest.Compute(stored.Payload.Span), stored.PayloadSha256);
    }

    [Fact]
    public async Task Malformed_batches_are_refused_and_change_nothing()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        NewEvent mutated = session.Events(new SessionWorkspaceMutated())[0];
        NewEvent[] tooMany = [.. Enumerable.Range(0, 257).Select(_ => session.Events(new SessionWorkspaceMutated())[0])];
        Task Append(StreamId stream, params NewEvent[] events) =>
            writer.AppendAsync(new AppendBatch(stream, stream == session.Stream ? session.Version : StreamVersion.Empty, events), Ct).AsTask();

        await JournalAssert.RejectedAsync(journal, ErrorCodes.BatchInvalid, () => Append(session.Stream));
        await JournalAssert.RejectedAsync(journal, ErrorCodes.BatchInvalid, () => Append(session.Stream, tooMany));
        await JournalAssert.RejectedAsync(journal, ErrorCodes.BatchInvalid, () => Append(StreamId.Journal, mutated));
        await JournalAssert.RejectedAsync(journal, ErrorCodes.BatchInvalid, () => Append(
            StreamId.Journal,
            EventRegistry.CreateEvent(EventId.New(journal.Ids), new EpochClosed(1))));
        await JournalAssert.RejectedAsync(journal, ErrorCodes.BatchInvalid, () => Append(
            session.Stream,
            EventRegistry.CreateEvent(EventId.New(journal.Ids), new EpochClosed(1))));
        await JournalAssert.RejectedAsync(journal, ErrorCodes.BatchInvalid, () => Append(session.Stream, mutated with { CorrelationId = "a\nb" }));
        await JournalAssert.RejectedAsync(journal, ErrorCodes.UnknownEventType, () => Append(session.Stream, mutated with { Type = NeverRegistered.EventType }));
        await JournalAssert.RejectedAsync(journal, ErrorCodes.JournalSchemaTooNew, () => Append(session.Stream, mutated with { SchemaVersion = 2 }));
        await JournalAssert.RejectedAsync(journal, ErrorCodes.PayloadNotCanonical, () => Append(session.Stream, mutated with { Payload = "{ }"u8.ToArray() }));
        await JournalAssert.RejectedAsync(journal, ErrorCodes.PayloadInvalid, () => Append(session.Stream, mutated with { Payload = "{\"x\":1}"u8.ToArray() }));
        await JournalAssert.RejectedAsync(journal, ErrorCodes.EntityNotFound, () => Append(StreamId.ForSession(new SessionId(999_999)), mutated));

        JournalAssert.Valid(journal);
    }

    [Fact]
    public async Task A_reused_event_id_is_refused_and_changes_nothing()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        NewEvent once = session.Events(new SessionWorkspaceMutated())[0];
        await writer.AppendAsync(new AppendBatch(session.Stream, session.Version, [once]), Ct);
        session.Version = session.Version.Advance(1);

        await JournalAssert.RejectedAsync(journal, ErrorCodes.EntityAlreadyExists, () =>
            writer.AppendAsync(new AppendBatch(session.Stream, session.Version, [once]), Ct).AsTask());

        await session.AppendAsync(new SessionWorkspaceMutated());
        JournalAssert.Valid(journal);
    }

    [Fact]
    public async Task Sixty_four_concurrent_producers_all_commit_in_order()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript[] sessions = new SessionScript[64];
        for (int i = 0; i < sessions.Length; i++)
        {
            sessions[i] = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        }

        await Task.WhenAll(sessions.Select(session => Task.Run(
            async () =>
            {
                for (int i = 0; i < 20; i++)
                {
                    await session.AppendAsync(new SessionWorkspaceMutated());
                }
            },
            Ct)));

        await using JournalReader reader = journal.OpenReader();
        Assert.Equal(2 + 64 + (64 * 20), (await reader.GetHeadAsync(Ct)).Seq.Value);
        foreach (SessionScript session in sessions)
        {
            SessionRow row = (await reader.FindSessionAsync(session.SessionId, Ct))!;
            Assert.Equal(20, row.WorkspaceMutationSeq);
            Assert.Equal(new StreamVersion(21), await reader.GetStreamVersionAsync(session.Stream, Ct));
        }

        JournalAssert.Valid(journal);
    }

    [Fact]
    public async Task A_clean_shutdown_records_the_closed_epoch_and_refuses_later_appends()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        journal.Clock.Advance(TimeSpan.FromMinutes(1));

        await writer.DisposeAsync();
        await writer.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.AppendAsync(new SessionWorkspaceMutated()));
        await using JournalReader reader = journal.OpenReader();
        EpochRow epoch = Assert.Single(await reader.ListEpochsAsync(Ct));
        JournalEvent last = (await reader.ReadAsync(new Seq(4), 1, Ct))[0];
        Assert.Equal(EventTypes.JournalEpochClosed, last.Type);
        Assert.Equal(EpochState.Closed, epoch.State);
        Assert.Equal(new Seq(1), epoch.FirstSeq);
        Assert.Equal(new Seq(4), epoch.LastSeq);
        Assert.Equal(journal.Clock.GetUtcNow(), epoch.ClosedUtc);
        Assert.False(File.Exists(journal.Paths.Database + "-wal") && new FileInfo(journal.Paths.Database + "-wal").Length > 0);
        JournalAssert.Valid(journal);
    }

    [Fact]
    public async Task Cancellation_is_honoured_before_a_batch_is_queued()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer
            .AppendAsync(new AppendBatch(session.Stream, session.Version, session.Events(new SessionWorkspaceMutated())), cancelled.Token)
            .AsTask());

        Assert.Equal(new Seq(3), (await JournalAssert.HeadAsync(journal)).Seq);
    }
}
