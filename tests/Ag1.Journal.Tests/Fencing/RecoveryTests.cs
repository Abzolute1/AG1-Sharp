using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Recovery;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Fencing;

/// <summary>
/// Recovery fencing (design spec §7.4, AC-1.15). The "kill" is simulated by abandoning a writer and opening
/// the next one without the lock, exactly the state a dead process leaves behind; real process kills are in the
/// crash tests.
/// </summary>
public sealed class RecoveryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reopening_after_a_kill_fences_the_epoch_and_makes_all_unfinished_work_terminal()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter dead = await journal.OpenWriterAsync();
        Unfinished work = await Unfinished.CreateAsync(dead, journal);
        JournalHead before = await JournalAssert.HeadAsync(journal);
        journal.Clock.Advance(TimeSpan.FromMinutes(5));

        await using JournalWriter writer = await journal.OpenWriterBypassingLockAsync();

        Assert.Equal(dead.Epoch.Next(), writer.Epoch);
        Assert.Equal(new RecoveryCounts(OperationsVoided: 4, OperationsInterrupted: 1, ApprovalsVoided: 2, TicketsVoided: 1, SessionsSuspended: 1), writer.Recovery);
        await using JournalReader reader = journal.OpenReader();
        IReadOnlyList<EpochRow> epochs = await reader.ListEpochsAsync(Ct);
        Assert.Equal((EpochState.Fenced, (Seq?)before.Seq, (DateTimeOffset?)journal.Clock.GetUtcNow()), (epochs[0].State, epochs[0].LastSeq, epochs[0].ClosedUtc));
        Assert.Equal((EpochState.Open, before.Seq.Next(), (Seq?)null), (epochs[1].State, epochs[1].FirstSeq, epochs[1].LastSeq));

        foreach (OperationId voided in new[] { work.Proposed, work.AwaitingRequested, work.AwaitingGranted, work.Authorized })
        {
            Assert.Equal(OperationState.Voided, (await reader.FindOperationAsync(voided, Ct))!.State);
        }

        OperationRow interrupted = (await reader.FindOperationAsync(work.Started, Ct))!;
        Assert.Equal((OperationState.Interrupted, EffectCertainty.Unknown), (interrupted.State, interrupted.Effect));
        Assert.Equal(OperationState.Succeeded, (await reader.FindOperationAsync(work.Succeeded, Ct))!.State);
        Assert.Equal(ApprovalState.Voided, (await reader.FindApprovalAsync(work.RequestedApproval, Ct))!.State);
        Assert.Equal(ApprovalState.Voided, (await reader.FindApprovalAsync(work.GrantedApproval, Ct))!.State);
        Assert.NotNull((await reader.FindTicketAsync(work.LiveTicket, Ct))!.VoidedSeq);
        Assert.Null((await reader.FindTicketAsync(work.UsedTicket, Ct))!.VoidedSeq);
        Assert.Equal(SessionState.Suspended, (await reader.FindSessionAsync(work.Busy.SessionId, Ct))!.State);
        // Revision 145: the idle session had nothing in flight, so it stays active.
        Assert.Equal(SessionState.Active, (await reader.FindSessionAsync(work.Idle.SessionId, Ct))!.State);
        Assert.Equal(SessionState.Suspended, (await reader.FindSessionAsync(work.AlreadySuspended.SessionId, Ct))!.State);
        Assert.Equal(SessionState.Closed, (await reader.FindSessionAsync(work.Closed.SessionId, Ct))!.State);
        Assert.Equal(dead.Epoch, (await reader.FindSessionAsync(work.Busy.SessionId, Ct))!.EpochLastActive);
        JournalAssert.Valid(journal);
        await dead.DisposeAsync();
    }

    [Fact]
    public async Task Recovery_records_what_it_did_as_events_of_the_new_epoch()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter dead = await journal.OpenWriterAsync();
        Unfinished work = await Unfinished.CreateAsync(dead, journal);
        JournalHead before = await JournalAssert.HeadAsync(journal);

        await using JournalWriter writer = await journal.OpenWriterBypassingLockAsync();

        await using JournalReader reader = journal.OpenReader();
        IReadOnlyList<JournalEvent> appended = await reader.ReadAsync(before.Seq.Next(), 100, Ct);
        EventPayload[] payloads = [.. appended.Select(static e => EventRegistry.Decode(e.Type, e.SchemaVersion, e.Payload.Span))];
        Assert.All(appended, e => Assert.Equal(writer.Epoch, e.Epoch));
        Assert.All(appended, e => Assert.Equal(journal.Clock.GetUtcNow(), e.OccurredUtc));
        Assert.Equal(11, appended.Count);
        Assert.Equal(4, payloads.OfType<OpVoided>().Count(static p => p.Reason == VoidReason.EpochFenced));
        Assert.Equal(new OpInterrupted(work.Started, EffectCertainty.Unknown), Assert.Single(payloads.OfType<OpInterrupted>()));
        Assert.Equal(2, payloads.OfType<ApprovalVoided>().Count(static p => p.Reason == VoidReason.EpochFenced));
        Assert.Equal(new TicketVoided(work.LiveTicket, VoidReason.EpochFenced), Assert.Single(payloads.OfType<TicketVoided>()));
        Assert.Equal(1, payloads.OfType<SessionSuspended>().Count(static p => p.Reason == SuspendReason.EpochFenced));
        Assert.DoesNotContain(appended, e => e.Stream == work.Idle.Stream);
        Assert.Equal(new EpochOpened(2, 1, 4242, "test", EpochState.Fenced), payloads[^2]);
        Assert.Equal(new RecoveryCompleted(2, 4, 1, 2, 1, 1), payloads[^1]);
        Assert.Equal([StreamId.Journal, StreamId.Journal], appended.TakeLast(2).Select(static e => e.Stream));

        // Within a session: tickets, approvals, operations, then the session itself.
        string[] busyTypes = [.. appended.Where(e => e.Stream == work.Busy.Stream).Select(static e => e.Type)];
        Assert.Equal(
            [
                EventTypes.TicketVoided, EventTypes.ApprovalVoided, EventTypes.ApprovalVoided, EventTypes.OpVoided, EventTypes.OpVoided,
                EventTypes.OpVoided, EventTypes.OpVoided, EventTypes.OpInterrupted, EventTypes.SessionSuspended,
            ],
            busyTypes,
            StringComparer.Ordinal);
        await dead.DisposeAsync();
    }

    [Fact]
    public async Task A_second_reopen_changes_nothing_but_the_epoch()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter dead = await journal.OpenWriterAsync();
        Unfinished work = await Unfinished.CreateAsync(dead, journal);
        JournalWriter second = await journal.OpenWriterBypassingLockAsync();
        JournalHead afterFirstRecovery = await JournalAssert.HeadAsync(journal);
        Snapshot before = await Snapshot.TakeAsync(journal, work);

        await using JournalWriter third = await journal.OpenWriterBypassingLockAsync();

        Assert.Equal(new Epoch(3), third.Epoch);
        Assert.Equal(default, third.Recovery);
        Assert.Equal(before, await Snapshot.TakeAsync(journal, work));
        await using JournalReader reader = journal.OpenReader();
        IReadOnlyList<JournalEvent> appended = await reader.ReadAsync(afterFirstRecovery.Seq.Next(), 10, Ct);
        Assert.Equal([EventTypes.JournalEpochOpened, EventTypes.JournalRecoveryCompleted], appended.Select(static e => e.Type), StringComparer.Ordinal);
        Assert.Equal(
            new RecoveryCompleted(3, 0, 0, 0, 0, 0),
            EventRegistry.Decode(appended[1].Type, appended[1].SchemaVersion, appended[1].Payload.Span));
        Assert.Equal([EpochState.Fenced, EpochState.Fenced, EpochState.Open], (await reader.ListEpochsAsync(Ct)).Select(static e => e.State));
        JournalAssert.Valid(journal);
        await second.DisposeAsync();
        await dead.DisposeAsync();
    }

    [Fact]
    public async Task After_a_clean_shutdown_the_previous_epoch_is_closed_not_fenced_and_work_is_still_made_terminal()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter first = await journal.OpenWriterAsync();
        Unfinished work = await Unfinished.CreateAsync(first, journal);
        await first.DisposeAsync();

        await using JournalWriter writer = await journal.OpenWriterAsync();

        Assert.Equal(new Epoch(2), writer.Epoch);
        Assert.Equal(4, writer.Recovery.OperationsVoided);
        await using JournalReader reader = journal.OpenReader();
        IReadOnlyList<EpochRow> epochs = await reader.ListEpochsAsync(Ct);
        Assert.Equal([EpochState.Closed, EpochState.Open], epochs.Select(static e => e.State));
        JournalHead head = await reader.GetHeadAsync(Ct);
        JournalEvent opened = (await reader.ReadAsync(new Seq(head.Seq.Value - 1), 1, Ct))[0];
        Assert.Equal(EpochState.Closed, ((EpochOpened)EventRegistry.Decode(opened.Type, opened.SchemaVersion, opened.Payload.Span)).PreviousEpochState);
        Assert.Equal(OperationState.Interrupted, (await reader.FindOperationAsync(work.Started, Ct))!.State);
        JournalAssert.Valid(journal);
    }

    [Fact]
    public async Task A_failure_inside_the_recovery_transaction_leaves_the_journal_byte_identical()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter first = await journal.OpenWriterAsync();
        Unfinished work = await Unfinished.CreateAsync(first, journal);
        using (var content = new MemoryStream([1, 2, 3]))
        {
            await first.Blobs.PutAsync(content, Ct);
        }

        await first.DisposeAsync();
        CommittedImage image = CommittedImage.Take(journal.Paths);
        JournalHead headBefore = await JournalAssert.HeadAsync(journal);
        Snapshot before = await Snapshot.TakeAsync(journal, work);
        var injected = new InvalidOperationException("injected failure before commit");

        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => journal.OpenWriterFailingInRecoveryAsync(injected));

        // Revision 12 (S-P1-45): the database with its log folded in, and the blob tree, byte for byte.
        Assert.Same(injected, thrown);
        Assert.Equal(image, CommittedImage.Take(journal.Paths));
        Assert.Equal(headBefore, await JournalAssert.HeadAsync(journal));
        Assert.Equal(before, await Snapshot.TakeAsync(journal, work));

        // Nothing was half-done: the next opener recovers from exactly the same state, and that changes the image.
        await using JournalWriter writer = await journal.OpenWriterAsync();
        Assert.Equal(new Epoch(2), writer.Epoch);
        Assert.Equal(new RecoveryCounts(4, 1, 2, 1, 1), writer.Recovery);
        Assert.NotEqual(image, CommittedImage.Take(journal.Paths));
        JournalAssert.Valid(journal);
    }

    [Fact]
    public async Task Recovery_grants_nothing_a_suspended_session_works_again_only_after_an_explicit_resume()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter first = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(first, journal.Ids, journal.Clock);
        await session.ProposeAsync();
        await first.DisposeAsync();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        session = session.ContinueWith(writer);

        // Created, proposed; then recovery's op.voided and session.suspended.
        session.Version = new StreamVersion(4);

        await JournalAssert.RejectedAsync(journal, ErrorCodes.PreconditionViolated, () => session.ProposeAsync());
        await session.AppendAsync(new SessionResumed());
        OperationId operation = await session.StartNewOperationAsync();

        await using JournalReader reader = journal.OpenReader();
        Assert.Equal(writer.Epoch, (await reader.FindOperationAsync(operation, Ct))!.EpochCreated);
        Assert.Equal(writer.Epoch, (await reader.FindSessionAsync(session.SessionId, Ct))!.EpochLastActive);
    }

    /// <summary>Revision 145: a session with nothing in flight when its writer ended stays active, and takes work with no resume.</summary>
    [Fact]
    public async Task A_session_that_was_idle_stays_active_and_takes_work_with_no_resume()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter first = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(first, journal.Ids, journal.Clock);
        OperationId done = await session.StartNewOperationAsync();
        await session.SucceedAsync(done);
        await first.DisposeAsync();

        await using JournalWriter writer = await journal.OpenWriterBypassingLockAsync();
        session = session.ContinueWith(writer);
        OperationId operation = await session.StartNewOperationAsync();

        Assert.Equal(new RecoveryCounts(0, 0, 0, 0, 0), writer.Recovery);
        await using JournalReader reader = journal.OpenReader();
        SessionRow row = (await reader.FindSessionAsync(session.SessionId, Ct))!;
        Assert.Equal(SessionState.Active, row.State);
        Assert.Equal(writer.Epoch, (await reader.FindOperationAsync(operation, Ct))!.EpochCreated);
        JournalAssert.Valid(journal);
    }

    [Fact]
    public async Task Recovery_handles_a_session_with_more_work_than_one_batch_can_hold()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter first = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(first, journal.Ids, journal.Clock);
        for (int i = 0; i < 300; i++)
        {
            await session.ProposeAsync();
        }

        await first.DisposeAsync();

        await using JournalWriter writer = await journal.OpenWriterAsync();

        Assert.Equal(new RecoveryCounts(300, 0, 0, 0, 1), writer.Recovery);
        JournalAssert.Valid(journal);
    }

    /// <summary>One of everything recovery must deal with, and a few things it must leave alone.</summary>
    private sealed record Unfinished(
        SessionScript Busy,
        SessionScript Idle,
        SessionScript AlreadySuspended,
        SessionScript Closed,
        OperationId Proposed,
        OperationId AwaitingRequested,
        OperationId AwaitingGranted,
        OperationId Authorized,
        OperationId Started,
        OperationId Succeeded,
        ApprovalId RequestedApproval,
        ApprovalId GrantedApproval,
        TicketId LiveTicket,
        TicketId UsedTicket)
    {
        public static async Task<Unfinished> CreateAsync(JournalWriter writer, TempJournal journal)
        {
            SessionScript busy = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            SessionScript idle = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            SessionScript suspended = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            await suspended.AppendAsync(new SessionSuspended(SuspendReason.Bug));
            SessionScript closed = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            await closed.AppendAsync(new SessionClosed());

            OperationId proposed = await busy.ProposeAsync();
            OperationId awaitingRequested = await busy.ProposeAsync();
            ApprovalId requestedApproval = await busy.AskAsync(awaitingRequested);
            OperationId awaitingGranted = await busy.ProposeAsync();
            ApprovalId grantedApproval = await busy.AskAsync(awaitingGranted);
            await busy.AppendAsync(new ApprovalGranted(grantedApproval));
            OperationId authorized = await busy.ProposeAsync();
            TicketId liveTicket = await busy.AuthorizeByPolicyAsync(authorized);
            OperationId started = await busy.ProposeAsync();
            TicketId usedTicket = await busy.AuthorizeByPolicyAsync(started);
            await busy.StartAsync(started, usedTicket);
            OperationId succeeded = await busy.StartNewOperationAsync();
            await busy.SucceedAsync(succeeded);
            OperationId denied = await busy.ProposeAsync();
            await busy.AppendAsync(new OpDenied(denied, "policy"));

            return new Unfinished(
                busy, idle, suspended, closed, proposed, awaitingRequested, awaitingGranted, authorized, started, succeeded,
                requestedApproval, grantedApproval, liveTicket, usedTicket);
        }
    }

    /// <summary>The projection rows of everything in <see cref="Unfinished"/>, for before/after comparison.</summary>
    private sealed record Snapshot(string Rows)
    {
        public static async Task<Snapshot> TakeAsync(TempJournal journal, Unfinished work)
        {
            await using JournalReader reader = journal.OpenReader();
            var rows = new List<object?>();
            foreach (SessionScript session in new[] { work.Busy, work.Idle, work.AlreadySuspended, work.Closed })
            {
                rows.Add(await reader.FindSessionAsync(session.SessionId, Ct));
            }

            foreach (OperationId operation in new[] { work.Proposed, work.AwaitingRequested, work.AwaitingGranted, work.Authorized, work.Started, work.Succeeded })
            {
                rows.Add(await reader.FindOperationAsync(operation, Ct));
            }

            rows.Add(await reader.FindApprovalAsync(work.RequestedApproval, Ct));
            rows.Add(await reader.FindApprovalAsync(work.GrantedApproval, Ct));
            rows.Add(await reader.FindTicketAsync(work.LiveTicket, Ct));
            rows.Add(await reader.FindTicketAsync(work.UsedTicket, Ct));
            return new Snapshot(string.Join('\n', rows));
        }
    }
}
