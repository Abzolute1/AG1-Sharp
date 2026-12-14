using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// Journal schema version 12 (the access levels of 2026-12-03): a version 11 journal is upgraded by the next writer, its events
/// unchanged, and its sessions then have the <c>access</c> column that holds Standard and Full access.
/// </summary>
public sealed class SchemaTwelveMigrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_version_11_journal_is_upgraded_by_the_next_writer_with_its_events_unchanged_and_a_place_for_the_new_levels()
    {
        using TempJournal journal = TempJournal.Create();
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            SessionScript script = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            OperationId operation = await script.ProposeAsync();
            await script.AppendAsync(new OpDenied(operation, "PolicyDenied"));
        }

        using (var tamper = new Tamper(journal))
        {
            tamper.DowngradeToVersionEleven();
            Assert.False(tamper.HasColumn("sessions", "access"));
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
            Assert.All(await reader.ListSessionsAsync(Ct), static session => Assert.Null(session.Mode));
        }

        using (var tamper = new Tamper(journal))
        {
            Assert.True(tamper.HasColumn("sessions", "access"));
            Assert.Contains("'FullAccess'", tamper.TableSql("sessions"), StringComparison.Ordinal);
        }

        Assert.True(journal.Verify().IsValid, journal.Verify().Detail);
    }

    private static string Stored(JournalEvent stored) =>
        $"{stored.Seq.Value}:{stored.Type}:{stored.SchemaVersion}:{Convert.ToHexString(stored.Payload.Span)}:{stored.PayloadSha256}:{stored.Hash}";
}
