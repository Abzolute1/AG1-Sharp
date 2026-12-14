using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// Journal schema migrations are numbered and forward-only (design spec §7.3.1). Versions 2, 3 and 4 only add
/// tables and columns with a default; version 5 rebuilds the approvals table with every row copied unchanged
/// (plan revision 25). An older journal is upgraded by the next writer without touching an event.
/// </summary>
public sealed class MigrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_journal_is_created_at_the_current_schema_version()
    {
        using TempJournal journal = TempJournal.Create();
        await using (await journal.OpenWriterAsync())
        {
        }

        await using JournalReader reader = journal.OpenReader();
        JournalStatistics statistics = await reader.GetStatisticsAsync(Ct);

        Assert.Equal(18, EventRegistry.JournalSchemaVersion);
        Assert.Equal(0, statistics.Artifacts);
        Assert.Equal(0, statistics.LedgerEntries);
        Assert.Equal(0, statistics.EgressRequests);
        Assert.Equal(0, statistics.PolicyEgressEntries);
        Assert.Equal(0, statistics.Turns);
        Assert.Equal(0, statistics.PolicyRules);
        Assert.Equal(0, statistics.WorkspaceGrants);
        Assert.Equal(0, statistics.ToolchainGrants);
        Assert.Empty(await reader.ListActiveWorkspaceGrantsAsync(Ct));
        Assert.Empty(await reader.ListActiveToolchainGrantsAsync(Ct));
    }

    [Fact]
    public async Task A_version_1_journal_is_upgraded_by_the_next_writer_without_changing_an_event()
    {
        using TempJournal journal = TempJournal.Create();
        JournalHead before = await WriteVersionOneJournalAsync(journal);

        JournalVerification tooOld = journal.Verify();
        Assert.False(tooOld.IsValid);
        Assert.Equal(ErrorCodes.JournalSchemaTooOld, tooOld.FailureCode);

        var workspace = new WorkspaceId(0x77);
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            await WorkspaceEvents.AppendAsync(journal, writer, workspace, WorkspaceEvents.Granted(workspace));
        }

        await using JournalReader reader = journal.OpenReader();
        IReadOnlyList<JournalEvent> old = await reader.ReadAsync(new Seq(1), (int)before.Seq.Value, Ct);
        Assert.Equal(before.Hash, old[^1].Hash);
        Assert.Equal(workspace, Assert.Single(await reader.ListActiveWorkspaceGrantsAsync(Ct)).WorkspaceId);
        Assert.True(journal.Verify().IsValid, journal.Verify().Detail);
    }

    [Fact]
    public async Task A_version_2_journal_is_upgraded_by_the_next_writer_with_untainted_sessions_and_the_default_policy()
    {
        using TempJournal journal = TempJournal.Create();
        SessionId session;
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            SessionScript script = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            await script.SucceedAsync(await script.StartNewOperationAsync());
            session = script.SessionId;
        }

        using (var tamper = new Tamper(journal))
        {
            tamper.DowngradeToVersionTwo();
        }

        JournalHead before = await JournalAssert.HeadAsync(journal);
        Assert.Equal(ErrorCodes.JournalSchemaTooOld, journal.Verify().FailureCode);
        await using (JournalReader old = journal.OpenReader())
        {
            JournalException error = await Assert.ThrowsAsync<JournalException>(async () => await old.GetPolicyAsync(Ct));
            Assert.Equal(ErrorCodes.JournalUnreadable, error.Code);
        }

        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            Assert.Equal(PolicyDocument.Default.Revision, (await ReadPolicyAsync(journal)).Revision);
            await PolicyStream.AppendAsync(journal, writer, PolicyStream.Mode(PolicyDocument.Default, SessionMode.ReadOnly));
        }

        await using JournalReader reader = journal.OpenReader();
        IReadOnlyList<JournalEvent> kept = await reader.ReadAsync(new Seq(1), (int)before.Seq.Value, Ct);
        Assert.Equal(before.Hash, kept[^1].Hash);
        Assert.False((await reader.FindSessionAsync(session, Ct))!.Tainted);
        Assert.Equal(SessionMode.ReadOnly, (await reader.GetPolicyAsync(Ct)).Mode);
        Assert.Equal(0, (await reader.GetStatisticsAsync(Ct)).Turns);
        Assert.True(journal.Verify().IsValid, journal.Verify().Detail);
    }

    [Fact]
    public async Task A_version_3_journal_is_upgraded_by_the_next_writer_with_no_context_key_and_an_empty_ledger()
    {
        using TempJournal journal = TempJournal.Create();
        SessionId session;
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            SessionScript script = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            await script.SucceedAsync(await script.StartNewOperationAsync());
            session = script.SessionId;
        }

        using (var tamper = new Tamper(journal))
        {
            tamper.DowngradeToVersionThree();
        }

        JournalHead before = await JournalAssert.HeadAsync(journal);
        Assert.Equal(ErrorCodes.JournalSchemaTooOld, journal.Verify().FailureCode);
        IReadOnlyList<string> written;
        await using (JournalReader old = journal.OpenReader())
        {
            JournalException error = await Assert.ThrowsAsync<JournalException>(async () => await old.ListLedgerAsync(session, Ct));
            Assert.Equal(ErrorCodes.JournalUnreadable, error.Code);
            written = [.. (await old.ReadAsync(new Seq(1), (int)before.Seq.Value, Ct)).Select(Stored)];
        }

        await using (await journal.OpenWriterAsync())
        {
        }

        await using JournalReader reader = journal.OpenReader();
        IReadOnlyList<JournalEvent> kept = await reader.ReadAsync(new Seq(1), (int)before.Seq.Value, Ct);
        Assert.Equal(before.Hash, kept[^1].Hash);

        // ADR-14: a migration never writes an event again. Every stored payload and hash of the older schema is
        // what it was, byte for byte, and the chain verifies over those stored bytes.
        Assert.Equal(written, kept.Select(Stored), StringComparer.Ordinal);
        SessionRow row = (await reader.FindSessionAsync(session, Ct))!;
        Assert.Null(row.ContextKey);
        Assert.Equal(default, row.LedgerSeq);
        Assert.Empty(await reader.ListLedgerAsync(session, Ct));
        Assert.Equal(0, (await reader.GetStatisticsAsync(Ct)).Artifacts);

        // The two egress tables of schema 4 are there after the upgrade, and empty.
        Assert.Empty(await reader.ListEgressAsync(Ct));
        Assert.Empty((await reader.GetPolicyAsync(Ct)).Egress);
        Assert.Equal((0, 0), ((await reader.GetStatisticsAsync(Ct)).EgressRequests, (await reader.GetStatisticsAsync(Ct)).PolicyEgressEntries));
        Assert.True(journal.Verify().IsValid, journal.Verify().Detail);
    }

    [Fact]
    public async Task A_version_4_journal_is_upgraded_by_the_next_writer_with_its_approvals_copied_unchanged()
    {
        using TempJournal journal = TempJournal.Create();
        ApprovalId approval;
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            SessionScript script = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            OperationId operation = await script.ProposeAsync();
            approval = await script.AskAsync(operation);
            await script.AppendAsync(new ApprovalGranted(approval));
            TicketId ticket = await script.ConsumeApprovalAsync(approval, operation);
            await script.StartAsync(operation, ticket);
            await script.SucceedAsync(operation);
        }

        ApprovalRow before;
        await using (JournalReader current = journal.OpenReader())
        {
            before = (await current.FindApprovalAsync(approval, Ct))!;
        }

        using (var tamper = new Tamper(journal))
        {
            tamper.DowngradeToVersionFour();
        }

        JournalHead head = await JournalAssert.HeadAsync(journal);
        Assert.Equal(ErrorCodes.JournalSchemaTooOld, journal.Verify().FailureCode);
        IReadOnlyList<string> written;
        await using (JournalReader old = journal.OpenReader())
        {
            JournalException error = await Assert.ThrowsAsync<JournalException>(async () => await old.FindApprovalAsync(approval, Ct));
            Assert.Equal(ErrorCodes.JournalUnreadable, error.Code);
            written = [.. (await old.ReadAsync(new Seq(1), (int)head.Seq.Value, Ct)).Select(Stored)];
        }

        await using (await journal.OpenWriterAsync())
        {
        }

        await using JournalReader reader = journal.OpenReader();
        Assert.Equal(written, (await reader.ReadAsync(new Seq(1), (int)head.Seq.Value, Ct)).Select(Stored), StringComparer.Ordinal);
        ApprovalRow after = (await reader.FindApprovalAsync(approval, Ct))!;
        Assert.Equal(before, after);
        Assert.Equal(Ag1.Domain.Authority.ApprovalSubjects.Operation, after.Subject);
        Assert.Null(after.Stream);
        Assert.True(journal.Verify().IsValid, journal.Verify().Detail);
    }

    [Fact]
    public async Task A_version_5_journal_is_upgraded_by_the_next_writer_with_every_approval_copied_and_the_new_tables_empty()
    {
        using TempJournal journal = TempJournal.Create();
        ApprovalId operationApproval;
        ApprovalId controlApproval = ApprovalId.New(journal.Ids);
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            // Both approvals end before the upgrade, so that the upgrading writer's recovery has nothing to void.
            SessionScript script = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            OperationId operation = await script.ProposeAsync();
            operationApproval = await script.AskAsync(operation);
            await script.AppendAsync(new ApprovalGranted(operationApproval));
            TicketId ticket = await script.ConsumeApprovalAsync(operationApproval, operation);
            await script.StartAsync(operation, ticket);
            await script.SucceedAsync(operation);
            WorkspaceId workspace = WorkspaceId.New(journal.Ids);
            await WorkspaceEvents.AppendAsync(
                journal,
                writer,
                workspace,
                new ApprovalControlRequested(controlApproval, Ag1.Domain.Authority.ApprovalSubjects.WorkspaceGrant, Sha256Digest.Compute("shown"u8), PolicyDocument.Default.Revision));
            await WorkspaceEvents.AppendAsync(journal, writer, workspace, new ApprovalDenied(controlApproval));
        }

        (ApprovalRow Operation, ApprovalRow Control) before;
        await using (JournalReader current = journal.OpenReader())
        {
            before = ((await current.FindApprovalAsync(operationApproval, Ct))!, (await current.FindApprovalAsync(controlApproval, Ct))!);
        }

        using (var tamper = new Tamper(journal))
        {
            tamper.DowngradeToVersionFive();
        }

        JournalHead head = await JournalAssert.HeadAsync(journal);
        Assert.Equal(ErrorCodes.JournalSchemaTooOld, journal.Verify().FailureCode);
        IReadOnlyList<string> written;
        await using (JournalReader old = journal.OpenReader())
        {
            written = [.. (await old.ReadAsync(new Seq(1), (int)head.Seq.Value, Ct)).Select(Stored)];
        }

        await using (await journal.OpenWriterAsync())
        {
        }

        await using (JournalReader reader = journal.OpenReader())
        {
            Assert.Equal(written, (await reader.ReadAsync(new Seq(1), (int)head.Seq.Value, Ct)).Select(Stored), StringComparer.Ordinal);
            Assert.Equal(before.Operation, await reader.FindApprovalAsync(operationApproval, Ct));
            Assert.Equal(before.Control, await reader.FindApprovalAsync(controlApproval, Ct));
        }

        using (var tamper = new Tamper(journal))
        {
            Assert.Equal(0, tamper.RowsInSchemaSixTables());
        }

        Assert.True(journal.Verify().IsValid, journal.Verify().Detail);
    }

    [Fact]
    public async Task A_version_6_journal_is_upgraded_by_the_next_writer_with_no_results_on_any_receipt()
    {
        // Plan revision 60, B5: version 7 adds a receipt's certified results; a receipt an older build wrote has none.
        using TempJournal journal = TempJournal.Create();
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            SessionScript script = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            OperationId operation = await script.ProposeAsync();
            await script.AppendAsync(new OpDenied(operation, "PolicyDenied"));
        }

        using (var tamper = new Tamper(journal))
        {
            tamper.DowngradeToVersionSix();
            Assert.False(tamper.HasColumn("verification_receipts", "results"));
        }

        JournalHead head = await JournalAssert.HeadAsync(journal);
        Assert.Equal(ErrorCodes.JournalSchemaTooOld, journal.Verify().FailureCode);
        IReadOnlyList<string> written;
        await using (JournalReader old = journal.OpenReader())
        {
            written = [.. (await old.ReadAsync(new Seq(1), (int)head.Seq.Value, Ct)).Select(Stored)];
        }

        await using (await journal.OpenWriterAsync())
        {
        }

        await using (JournalReader reader = journal.OpenReader())
        {
            Assert.Equal(written, (await reader.ReadAsync(new Seq(1), (int)head.Seq.Value, Ct)).Select(Stored), StringComparer.Ordinal);
        }

        using (var tamper = new Tamper(journal))
        {
            Assert.True(tamper.HasColumn("verification_receipts", "results"));
        }

        Assert.True(journal.Verify().IsValid, journal.Verify().Detail);
    }

    [Fact]
    public async Task A_version_8_journal_is_upgraded_by_the_next_writer_with_its_events_unchanged_and_no_mcp_server()
    {
        // Plan revision 109, design notes C8: version 9 adds the MCP tables and two approval subjects.
        using TempJournal journal = TempJournal.Create();
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            SessionScript script = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            OperationId operation = await script.ProposeAsync();
            await script.AppendAsync(new OpDenied(operation, "PolicyDenied"));
        }

        using (var tamper = new Tamper(journal))
        {
            tamper.DowngradeToVersionEight();
            Assert.False(tamper.HasColumn("mcp_servers", "name"));
            Assert.False(tamper.HasColumn("mcp_tools", "tool"));
        }

        JournalHead head = await JournalAssert.HeadAsync(journal);
        Assert.Equal(ErrorCodes.JournalSchemaTooOld, journal.Verify().FailureCode);
        IReadOnlyList<string> written;
        await using (JournalReader old = journal.OpenReader())
        {
            written = [.. (await old.ReadAsync(new Seq(1), (int)head.Seq.Value, Ct)).Select(Stored)];
        }

        await using (await journal.OpenWriterAsync())
        {
        }

        await using (JournalReader reader = journal.OpenReader())
        {
            Assert.Equal(written, (await reader.ReadAsync(new Seq(1), (int)head.Seq.Value, Ct)).Select(Stored), StringComparer.Ordinal);
            Assert.Empty(await reader.ListMcpServersAsync(Ct));
            Assert.Empty(await reader.ListMcpToolsAsync(Ct));
        }

        Assert.True(journal.Verify().IsValid, journal.Verify().Detail);
    }

    [Fact]
    public async Task A_reader_of_a_version_1_journal_reads_events_but_has_no_grants_to_read()
    {
        using TempJournal journal = TempJournal.Create();
        JournalHead before = await WriteVersionOneJournalAsync(journal);

        await using JournalReader reader = journal.OpenReader();

        Assert.Equal(before, await reader.GetHeadAsync(Ct));
        Assert.Equal(before.Seq.Value, (await reader.ReadAsync(new Seq(1), JournalReader.MaxPageSize, Ct)).Count);
        JournalException error = await Assert.ThrowsAsync<JournalException>(async () => await reader.ListActiveWorkspaceGrantsAsync(Ct));
        Assert.Equal(ErrorCodes.JournalUnreadable, error.Code);
    }

    /// <summary>An event as it is stored: its type, its payload bytes and the hashes over them.</summary>
    private static string Stored(JournalEvent stored) =>
        $"{stored.Seq.Value}:{stored.Type}:{stored.SchemaVersion}:{Convert.ToHexString(stored.Payload.Span)}:{stored.PayloadSha256}:{stored.Hash}";

    private static async Task<PolicyDocument> ReadPolicyAsync(TempJournal journal)
    {
        await using JournalReader reader = journal.OpenReader();
        return await reader.GetPolicyAsync(Ct);
    }

    /// <summary>Writes a journal with one session and one settled operation, then makes the file what a version 1 build wrote.</summary>
    private static async Task<JournalHead> WriteVersionOneJournalAsync(TempJournal journal)
    {
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            await session.SucceedAsync(await session.StartNewOperationAsync());
        }

        using (var tamper = new Tamper(journal))
        {
            tamper.DowngradeToVersionOne();
        }

        return await JournalAssert.HeadAsync(journal);
    }
}
