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
/// Recovery and turns (design spec §7.4, journal schema 3): a turn that an earlier writer left open can never
/// continue, so the next writer ends it as interrupted.
/// </summary>
public sealed class TurnRecoveryTests
{
    private static readonly Sha256Digest Digest = Sha256Digest.Compute("turn"u8);
    private static readonly TurnId OpenTurn = new(0x51);
    private static readonly TurnId EndedTurn = new(0x52);
    private static readonly TurnId HaltedTurn = new(0x53);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reopening_after_a_kill_ends_every_open_turn_as_interrupted()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter dead = await journal.OpenWriterAsync();
        Sessions sessions = await Sessions.CreateAsync(dead, journal);
        JournalHead before = await JournalAssert.HeadAsync(journal);

        await using JournalWriter writer = await journal.OpenWriterBypassingLockAsync();

        Assert.Equal(new RecoveryCounts(OperationsVoided: 0, OperationsInterrupted: 1, ApprovalsVoided: 0, TicketsVoided: 0, SessionsSuspended: 1), writer.Recovery);
        await using JournalReader reader = journal.OpenReader();
        TurnRow open = (await reader.FindTurnAsync(OpenTurn, Ct))!;
        TurnRow halted = (await reader.FindTurnAsync(HaltedTurn, Ct))!;
        Assert.Equal((TurnState.Ended, TurnOutcome.Interrupted, 0, 1), (open.State, open.Outcome, open.Requests, open.PendingRequest));
        Assert.Equal((TurnState.Ended, TurnOutcome.Interrupted), (halted.State, halted.Outcome));
        Assert.Equal(TurnOutcome.EndTurn, (await reader.FindTurnAsync(EndedTurn, Ct))!.Outcome);
        Assert.Null(await reader.FindOpenTurnAsync(sessions.Busy.SessionId, Ct));

        // Within a session the turn ends after its operations and before the session is suspended.
        IReadOnlyList<JournalEvent> appended = await reader.ReadAsync(before.Seq.Next(), 100, Ct);
        Assert.Equal(
            [EventTypes.OpInterrupted, EventTypes.TurnEnded, EventTypes.SessionSuspended],
            appended.Where(e => e.Stream == sessions.Busy.Stream).Select(static e => e.Type),
            StringComparer.Ordinal);
        Assert.Equal([EventTypes.TurnEnded], appended.Where(e => e.Stream == sessions.Halted.Stream).Select(static e => e.Type), StringComparer.Ordinal);
        // Revision 145: the session whose turn had ended had nothing in flight, so it is not suspended.
        Assert.DoesNotContain(appended, e => e.Stream == sessions.Done.Stream);
        JournalAssert.Valid(journal);
        await dead.DisposeAsync();
    }

    [Fact]
    public async Task A_second_reopen_finds_no_turn_to_end()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter dead = await journal.OpenWriterAsync();
        await Sessions.CreateAsync(dead, journal);
        JournalWriter second = await journal.OpenWriterBypassingLockAsync();
        JournalHead afterFirstRecovery = await JournalAssert.HeadAsync(journal);

        await using JournalWriter third = await journal.OpenWriterBypassingLockAsync();

        Assert.Equal(default, third.Recovery);
        await using JournalReader reader = journal.OpenReader();
        IReadOnlyList<JournalEvent> appended = await reader.ReadAsync(afterFirstRecovery.Seq.Next(), 10, Ct);
        Assert.Equal([EventTypes.JournalEpochOpened, EventTypes.JournalRecoveryCompleted], appended.Select(static e => e.Type), StringComparer.Ordinal);
        JournalAssert.Valid(journal);
        await second.DisposeAsync();
        await dead.DisposeAsync();
    }

    [Fact]
    public async Task A_resumed_session_starts_a_new_turn_and_the_interrupted_one_stays_ended()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter first = await journal.OpenWriterAsync();
        Sessions sessions = await Sessions.CreateAsync(first, journal);
        await first.DisposeAsync();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript busy = sessions.Busy.ContinueWith(writer);
        await using (JournalReader versions = journal.OpenReader())
        {
            busy.Version = await versions.GetStreamVersionAsync(busy.Stream, Ct);
        }

        var next = new TurnId(0x61);
        await JournalAssert.RejectedAsync(journal, ErrorCodes.PreconditionViolated, () => busy.AppendAsync(Started(next, busy)));
        await busy.AppendAsync(new SessionResumed());
        await JournalAssert.RejectedAsync(journal, ErrorCodes.PreconditionViolated, () => busy.AppendAsync(new TurnEnded(OpenTurn, TurnOutcome.EndTurn)));
        await busy.AppendAsync(Started(next, busy));

        await using JournalReader reader = journal.OpenReader();
        Assert.Equal(next, (await reader.FindOpenTurnAsync(busy.SessionId, Ct))!.TurnId);
        Assert.Equal(TurnOutcome.Interrupted, (await reader.FindTurnAsync(OpenTurn, Ct))!.Outcome);
        JournalAssert.Valid(journal);
    }

    private static TurnStarted Started(TurnId turn, SessionScript session) => new(turn, Digest, 4, Digest, session.Policy);

    /// <summary>
    /// A session with an open turn that has a request out and an operation running, one whose turn ended, and one
    /// that was suspended with its turn still open.
    /// </summary>
    private sealed record Sessions(SessionScript Busy, SessionScript Done, SessionScript Halted)
    {
        public static async Task<Sessions> CreateAsync(JournalWriter writer, TempJournal journal)
        {
            SessionScript busy = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            SessionScript done = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            SessionScript halted = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);

            await busy.AppendAsync(
                Started(OpenTurn, busy),
                new ContextCompiled(OpenTurn, 1, Digest, new ContextStats(1, 10, 10, 0, 5)),
                new TurnModelRequested(OpenTurn, 1, Digest));
            await busy.StartNewOperationAsync();
            await done.AppendAsync(Started(EndedTurn, done), new TurnEnded(EndedTurn, TurnOutcome.EndTurn));
            await halted.AppendAsync(Started(HaltedTurn, halted), new SessionSuspended(SuspendReason.Bug));
            return new Sessions(busy, done, halted);
        }
    }
}
