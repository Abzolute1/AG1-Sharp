using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Recovery;
using Ag1.Domain.StateMachines;
using Ag1.Journal.CrashTests.Support;
using Ag1.Journal.Rows;
using Ag1.Testing.Journals;

namespace Ag1.Journal.CrashTests.Crash;

/// <summary>
/// Recovery fencing after a real kill (design spec AC-1.15): a writer process leaves every kind of unfinished
/// work in the journal and is killed with <c>Process.Kill()</c>. Reopening yields the next epoch, the previous one
/// <c>Fenced</c>; every operation in <c>Proposed</c>, <c>AwaitingApproval</c> or <c>Authorized</c> is voided, every
/// <c>Started</c> one interrupted with an unknown effect, every requested or granted approval voided, every
/// unconsumed ticket voided, every active session suspended; one <c>journal.recovery_completed</c> carries the
/// counts. A second reopen changes nothing but the epoch. A failure injected inside the recovery transaction leaves
/// the journal byte-identical, as revision 12 defines it (<see cref="CommittedImage"/>).
/// </summary>
public sealed class RecoveryAfterKillTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task After_a_kill_reopening_fences_the_epoch_and_makes_every_unfinished_thing_terminal()
    {
        using TempJournal journal = TempJournal.Create();
        using CrashWriterProcess killed = CrashWriterProcess.Start("--dir", journal.Directory, "--unfinished");
        if (!await killed.ReadUntilAsync("READY"))
        {
            // Its error output can be read to the end only once it has ended, which it has here.
            Assert.Fail("the writer ended before it had left its work: " + await killed.ReadErrorAsync());
        }

        Dictionary<string, string> ids = killed.OtherLines
            .Where(static line => line.StartsWith("UNFINISHED ", StringComparison.Ordinal))
            .Select(static line => line.Split(' '))
            .ToDictionary(static parts => parts[1], static parts => parts[2], StringComparer.Ordinal);
        await killed.KillAsync();
        JournalHead before;
        await using (JournalReader beforeReader = journal.OpenReader())
        {
            before = await beforeReader.GetHeadAsync(Ct);
        }

        await using (JournalWriter reopened = await journal.OpenWriterAsync())
        {
            Assert.Equal(before.Epoch.Next(), reopened.Epoch);
            Assert.Equal(new RecoveryCounts(OperationsVoided: 4, OperationsInterrupted: 1, ApprovalsVoided: 2, TicketsVoided: 1, SessionsSuspended: 1), reopened.Recovery);
        }

        await using JournalReader reader = journal.OpenReader();
        IReadOnlyList<EpochRow> epochs = await reader.ListEpochsAsync(Ct);
        Assert.Equal((EpochState.Fenced, (Seq?)before.Seq), (epochs[^2].State, epochs[^2].LastSeq));
        Assert.Equal(EpochState.Closed, epochs[^1].State);
        foreach (string voided in new[] { "proposed", "awaiting-requested", "awaiting-granted", "authorized" })
        {
            Assert.Equal(OperationState.Voided, (await reader.FindOperationAsync(OperationId.Parse(ids[voided]), Ct))!.State);
        }

        OperationRow interrupted = (await reader.FindOperationAsync(OperationId.Parse(ids["started"]), Ct))!;
        Assert.Equal((OperationState.Interrupted, EffectCertainty.Unknown), (interrupted.State, interrupted.Effect));
        Assert.Equal(OperationState.Succeeded, (await reader.FindOperationAsync(OperationId.Parse(ids["succeeded"]), Ct))!.State);
        Assert.Equal(OperationState.Denied, (await reader.FindOperationAsync(OperationId.Parse(ids["denied"]), Ct))!.State);
        Assert.Equal(ApprovalState.Voided, (await reader.FindApprovalAsync(ApprovalId.Parse(ids["requested-approval"]), Ct))!.State);
        Assert.Equal(ApprovalState.Voided, (await reader.FindApprovalAsync(ApprovalId.Parse(ids["granted-approval"]), Ct))!.State);
        Assert.NotNull((await reader.FindTicketAsync(TicketId.Parse(ids["live-ticket"]), Ct))!.VoidedSeq);
        Assert.Null((await reader.FindTicketAsync(TicketId.Parse(ids["used-ticket"]), Ct))!.VoidedSeq);
        Assert.Equal(SessionState.Suspended, (await reader.FindSessionAsync(SessionId.Parse(ids["busy"]), Ct))!.State);
        // Revision 145: the idle session had nothing in flight, so it stays active.
        Assert.Equal(SessionState.Active, (await reader.FindSessionAsync(SessionId.Parse(ids["idle"]), Ct))!.State);
        Assert.Equal(SessionState.Suspended, (await reader.FindSessionAsync(SessionId.Parse(ids["suspended"]), Ct))!.State);
        Assert.Equal(SessionState.Closed, (await reader.FindSessionAsync(SessionId.Parse(ids["closed"]), Ct))!.State);

        IReadOnlyList<JournalEvent> appended = await reader.ReadAsync(before.Seq.Next(), 100, Ct);
        RecoveryCompleted completed = Assert.Single(appended.Where(static e => string.Equals(e.Type, EventTypes.JournalRecoveryCompleted, StringComparison.Ordinal)).Select(static e => (RecoveryCompleted)EventRegistry.Decode(e.Type, e.SchemaVersion, e.Payload.Span)));
        Assert.Equal(new RecoveryCompleted(before.Epoch.Next().Value, 4, 1, 2, 1, 1), completed);

        // A second reopen changes nothing but the epoch.
        string rowsBefore = await RowsAsync(reader, ids);
        JournalHead afterFirst = await reader.GetHeadAsync(Ct);
        await using (JournalWriter second = await journal.OpenWriterAsync())
        {
            Assert.Equal(default, second.Recovery);
        }

        Assert.Equal(rowsBefore, await RowsAsync(reader, ids));
        // What the second reopen appended is its epoch's own record: opened, nothing recovered, closed again.
        IReadOnlyList<JournalEvent> afterSecond = await reader.ReadAsync(afterFirst.Seq.Next(), 100, Ct);
        Assert.Equal([EventTypes.JournalEpochOpened, EventTypes.JournalRecoveryCompleted, EventTypes.JournalEpochClosed], afterSecond.Select(static e => e.Type), StringComparer.Ordinal);
        Assert.Equal(new RecoveryCompleted(before.Epoch.Next().Next().Value, 0, 0, 0, 0, 0), EventRegistry.Decode(afterSecond[1].Type, afterSecond[1].SchemaVersion, afterSecond[1].Payload.Span));
    }

    [Fact]
    public async Task After_a_kill_a_failure_inside_the_recovery_transaction_leaves_the_journal_byte_identical()
    {
        using TempJournal journal = TempJournal.Create();
        using (CrashWriterProcess killed = CrashWriterProcess.Start("--dir", journal.Directory, "--unfinished"))
        {
            if (!await killed.ReadUntilAsync("READY"))
            {
                Assert.Fail("the writer ended before it had left its work: " + await killed.ReadErrorAsync());
            }

            await killed.KillAsync();
        }

        // Revision 12 (S-P1-45, B-P4-02): the database with its log folded in, and the blob tree, byte for byte.
        CommittedImage before = CommittedImage.Take(journal.Paths);
        Assert.Equal(1, before.BlobFileCount);
        var injected = new InvalidOperationException("injected failure before commit");

        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => journal.OpenWriterFailingInRecoveryAsync(injected));

        Assert.Same(injected, thrown);
        Assert.Equal(before, CommittedImage.Take(journal.Paths));

        // The comparison is not blind: the recovery that commits changes the database, and recovers all of it.
        await using (JournalWriter reopened = await journal.OpenWriterAsync())
        {
            Assert.Equal(new RecoveryCounts(OperationsVoided: 4, OperationsInterrupted: 1, ApprovalsVoided: 2, TicketsVoided: 1, SessionsSuspended: 1), reopened.Recovery);
        }

        CommittedImage recovered = CommittedImage.Take(journal.Paths);
        Assert.NotEqual(before, recovered);
        Assert.True(before.HasSameBlobsAs(recovered), "recovery changed the blob tree");
    }

    /// <summary>Every row the unfinished work left, as text, for a before-and-after comparison.</summary>
    private static async Task<string> RowsAsync(JournalReader reader, Dictionary<string, string> ids)
    {
        var rows = new List<object?>();
        foreach (string session in new[] { "busy", "idle", "suspended", "closed" })
        {
            rows.Add(await reader.FindSessionAsync(SessionId.Parse(ids[session]), Ct));
        }

        foreach (string operation in new[] { "proposed", "awaiting-requested", "awaiting-granted", "authorized", "started", "succeeded", "denied" })
        {
            rows.Add(await reader.FindOperationAsync(OperationId.Parse(ids[operation]), Ct));
        }

        rows.Add(await reader.FindApprovalAsync(ApprovalId.Parse(ids["requested-approval"]), Ct));
        rows.Add(await reader.FindApprovalAsync(ApprovalId.Parse(ids["granted-approval"]), Ct));
        rows.Add(await reader.FindTicketAsync(TicketId.Parse(ids["live-ticket"]), Ct));
        rows.Add(await reader.FindTicketAsync(TicketId.Parse(ids["used-ticket"]), Ct));
        return string.Join('\n', rows);
    }
}
