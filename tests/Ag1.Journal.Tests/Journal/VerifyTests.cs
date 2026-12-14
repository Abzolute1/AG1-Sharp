using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// Full verification (AC-1.10): it passes on every journal the tests produce, and flipping any single byte of any
/// payload, hash or prev_hash makes it fail and name the first bad sequence number.
/// </summary>
public sealed class VerifyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_journal_with_history_across_epochs_verifies()
    {
        using TempJournal journal = TempJournal.Create();
        Built built = await BuildAsync(journal);

        JournalVerification verification = journal.Verify();

        Assert.True(verification.IsValid, verification.Detail);
        Assert.Equal(built.Head.Seq.Value, verification.EventCount);
        Assert.Equal(built.Head.Seq, verification.HeadSeq);
        Assert.Equal(new Epoch(2), verification.Epoch);
        Assert.Null(verification.FailureCode);
        Assert.Null(verification.FirstBadSeq);
        Assert.Empty(verification.OrphanBlobs);
        Assert.True(built.Head.Seq.Value >= 30, "the fixture should be a non-trivial journal");
    }

    [Fact]
    public async Task Flipping_any_single_byte_of_any_payload_hash_or_prev_hash_names_the_first_bad_sequence()
    {
        // Every byte of every event's three protected columns, one at a time, of a journal across two epochs. The
        // same journal is built once per worker and the events are split among the identical copies, so that every
        // position is still checked, in a fraction of the time.
        int workers = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);
        var journals = new List<TempJournal>();
        try
        {
            var heads = new List<JournalHead>();
            for (int worker = 0; worker < workers; worker++)
            {
                TempJournal journal = TempJournal.Create();
                journals.Add(journal);
                heads.Add((await BuildAsync(journal)).Head);
            }

            Assert.All(heads, head => Assert.Equal(heads[0], head));
            long last = heads[0].Seq.Value;
            (long Positions, long Checks)[] done = await Task.WhenAll(journals.Select((journal, worker) => Task.Run(() => FlipEveryByte(journal, worker, workers, last), Ct)));

            Assert.Equal(done.Sum(static part => part.Positions), done.Sum(static part => part.Checks));
            Assert.True(done.Sum(static part => part.Positions) > last * 64, "every event has at least its two 32-byte digests");
            Assert.All(journals, static journal => Assert.True(journal.Verify().IsValid, "restoring every byte must restore validity"));
        }
        finally
        {
            foreach (TempJournal journal in journals)
            {
                journal.Dispose();
            }
        }
    }

    [Fact]
    public async Task A_removed_event_is_noticed_at_its_position()
    {
        using TempJournal journal = TempJournal.Create();
        await BuildAsync(journal);
        using var tamper = new Tamper(journal);

        tamper.DeleteEvent(9);
        JournalVerification verification = journal.Verify();

        Assert.False(verification.IsValid);
        Assert.Equal(ErrorCodes.HashChainBroken, verification.FailureCode);
        Assert.Equal(new Seq(9), verification.FirstBadSeq);
        Assert.Equal(8, verification.EventCount);
    }

    [Fact]
    public async Task A_head_that_is_not_the_last_event_is_noticed()
    {
        using TempJournal journal = TempJournal.Create();
        Built built = await BuildAsync(journal);
        using var tamper = new Tamper(journal);

        tamper.SetMetaHeadSeq(built.Head.Seq.Value - 1);
        JournalVerification verification = journal.Verify();

        Assert.False(verification.IsValid);
        Assert.Equal(ErrorCodes.HashChainBroken, verification.FailureCode);
    }

    [Fact]
    public async Task Projections_that_differ_from_the_events_are_noticed()
    {
        using TempJournal journal = TempJournal.Create();
        Built built = await BuildAsync(journal);
        using var tamper = new Tamper(journal);

        tamper.SetOperationState(built.Succeeded.ToString(), "Authorized");
        JournalVerification state = journal.Verify();
        tamper.SetOperationState(built.Succeeded.ToString(), "Succeeded");
        tamper.SetSessionMutationSeq(built.Session.ToString(), 99);
        JournalVerification counter = journal.Verify();
        tamper.SetSessionMutationSeq(built.Session.ToString(), 1);
        tamper.ClearTicketConsumption(built.UsedTicket.ToString());
        JournalVerification ticket = journal.Verify();

        Assert.Equal(ErrorCodes.ProjectionMismatch, state.FailureCode);
        Assert.Contains("operations", state.Detail, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.ProjectionMismatch, counter.FailureCode);
        Assert.Contains("sessions", counter.Detail, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.ProjectionMismatch, ticket.FailureCode);
        Assert.Contains("tickets", ticket.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_event_type_fails_verification_even_when_the_chain_is_intact()
    {
        using TempJournal journal = TempJournal.Create();
        Built built = await BuildAsync(journal);
        using var tamper = new Tamper(journal);

        tamper.RewriteLastEvent(built.Last, NeverRegistered.EventType, 1);
        JournalVerification verification = journal.Verify();

        Assert.False(verification.IsValid);
        Assert.Equal(ErrorCodes.UnknownEventType, verification.FailureCode);
        Assert.Equal(built.Head.Seq, verification.FirstBadSeq);
    }

    [Fact]
    public async Task A_schema_version_newer_than_the_registry_fails_verification_and_is_never_skipped()
    {
        using TempJournal journal = TempJournal.Create();
        Built built = await BuildAsync(journal);
        using var tamper = new Tamper(journal);

        tamper.RewriteLastEvent(built.Last, built.Last.Type, 2);
        JournalVerification verification = journal.Verify();

        Assert.False(verification.IsValid);
        Assert.Equal(ErrorCodes.JournalSchemaTooNew, verification.FailureCode);
        Assert.Equal(built.Head.Seq, verification.FirstBadSeq);
    }

    [Fact]
    public async Task A_database_from_a_newer_or_a_foreign_application_is_refused()
    {
        using TempJournal newer = TempJournal.Create();
        await BuildAsync(newer);
        using (var tamper = new Tamper(newer))
        {
            tamper.SetUserVersion99();
        }

        using TempJournal foreign = TempJournal.Create();
        await BuildAsync(foreign);
        using (var tamper = new Tamper(foreign))
        {
            tamper.SetForeignApplicationId();
        }

        Assert.Equal(ErrorCodes.JournalSchemaTooNew, newer.Verify().FailureCode);
        Assert.Equal(ErrorCodes.NotAJournal, foreign.Verify().FailureCode);
        Assert.Equal(ErrorCodes.JournalSchemaTooNew, (await Assert.ThrowsAsync<JournalException>(() => newer.OpenWriterAsync())).Code);
        Assert.Equal(ErrorCodes.NotAJournal, (await Assert.ThrowsAsync<JournalException>(() => foreign.OpenWriterAsync())).Code);
    }

    [Fact]
    public async Task A_file_that_is_not_a_database_is_damage_and_a_missing_journal_is_unreadable()
    {
        using TempJournal garbage = TempJournal.Create();
        garbage.MarkDamaged();
        await File.WriteAllBytesAsync(garbage.Paths.Database, [.. Enumerable.Range(0, 4096).Select(static i => (byte)(i * 31))], Ct);
        using TempJournal missing = TempJournal.Create();

        JournalVerification verification = garbage.Verify();
        JournalException unreadable = Assert.Throws<JournalException>(() => missing.Verify());
        JournalException notOpenable = await Assert.ThrowsAsync<JournalException>(() => garbage.OpenWriterAsync());

        Assert.False(verification.IsValid);
        Assert.Equal(ErrorCodes.NotAJournal, verification.FailureCode);
        Assert.Equal(ErrorCodes.JournalUnreadable, unreadable.Code);
        Assert.Equal(ErrorCodes.NotAJournal, notOpenable.Code);
        Assert.Equal(ErrorClass.Integrity, notOpenable.Class);
    }

    [Fact]
    public async Task A_writer_refuses_to_open_when_the_recent_chain_is_broken()
    {
        using TempJournal journal = TempJournal.Create();
        Built built = await BuildAsync(journal);
        using (var tamper = new Tamper(journal))
        {
            tamper.FlipByte(built.Head.Seq.Value, Tamper.Column.Payload, 0);
        }

        JournalException error = await Assert.ThrowsAsync<JournalException>(() => journal.OpenWriterAsync());

        Assert.Equal(ErrorCodes.HashChainBroken, error.Code);
        Assert.Equal(ErrorClass.Integrity, error.Class);
        Assert.Equal(built.Head, await JournalAssert.HeadAsync(journal));
    }

    [Fact]
    public async Task Verification_runs_beside_an_open_writer()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        await session.StartNewOperationAsync();

        JournalVerification verification = journal.Verify();

        Assert.True(verification.IsValid, verification.Detail);
        Assert.Equal(8, verification.EventCount);
    }

    /// <summary>A journal with two epochs, approvals, tickets, every operation outcome and a recovery in the middle.</summary>
    private static async Task<Built> BuildAsync(TempJournal journal)
    {
        OperationId succeeded;
        TicketId usedTicket;
        SessionScript session;
        await using (JournalWriter first = await journal.OpenWriterAsync())
        {
            session = await SessionScript.CreateAsync(first, journal.Ids, journal.Clock);
            succeeded = await session.ProposeAsync();
            usedTicket = await session.AuthorizeByPolicyAsync(succeeded);
            await session.StartAsync(succeeded, usedTicket);
            await session.AppendAsync(new OpSucceeded(succeeded, Sha256Digest.Compute("r"u8), EffectCertainty.Committed), new SessionWorkspaceMutated(succeeded));
            OperationId approved = await session.ProposeAsync();
            ApprovalId approval = await session.AskAsync(approved);
            journal.Clock.Advance(TimeSpan.FromSeconds(3));
            await session.AppendAsync(new ApprovalGranted(approval));
            TicketId ticket = await session.ConsumeApprovalAsync(approval, approved);
            await session.StartAsync(approved, ticket);
            await session.AppendAsync(new OpFailed(approved, Sha256Digest.Compute("e"u8), EffectCertainty.None, "AG1-JRN-003"));
            await session.ProposeAsync();
            await session.StartNewOperationAsync();
        }

        journal.Clock.Advance(TimeSpan.FromMinutes(1));
        await using (JournalWriter second = await journal.OpenWriterAsync())
        {
            session = session.ContinueWith(second);
            await using JournalReader versionReader = journal.OpenReader();
            session.Version = await versionReader.GetStreamVersionAsync(session.Stream, Ct);
            await session.AppendAsync(new SessionResumed());
            await session.StartNewOperationAsync();
        }

        await using JournalReader reader = journal.OpenReader();
        JournalHead head = await reader.GetHeadAsync(Ct);
        JournalEvent last = (await reader.ReadAsync(head.Seq, 1, Ct))[0];
        return new Built(head, last, session.SessionId, succeeded, usedTicket);
    }

    private sealed record Built(JournalHead Head, JournalEvent Last, SessionId Session, OperationId Succeeded, TicketId UsedTicket);

    /// <summary>Flips, verifies and restores every byte of the events <c>worker</c>, <c>worker + workers</c>, … of one copy.</summary>
    private static (long Positions, long Checks) FlipEveryByte(TempJournal journal, int worker, int workers, long last)
    {
        using var tamper = new Tamper(journal);
        long positions = 0;
        long checks = 0;
        for (long seq = 1 + worker; seq <= last; seq += workers)
        {
            foreach (Tamper.Column column in Enum.GetValues<Tamper.Column>())
            {
                int length = tamper.Length(seq, column);
                positions += length;
                for (int index = 0; index < length; index++)
                {
                    tamper.FlipByte(seq, column, index);

                    JournalVerification verification = journal.Verify();

                    Assert.False(verification.IsValid, $"seq {seq} {column} byte {index} went unnoticed");
                    Assert.Equal(ErrorCodes.HashChainBroken, verification.FailureCode);
                    Assert.Equal(new Seq(seq), verification.FirstBadSeq);
                    tamper.FlipByte(seq, column, index);
                    checks++;
                }
            }
        }

        return (positions, checks);
    }
}
