using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// Journal schema version 11 (the cost meter of 2026-12-03): a version 10 journal is upgraded by the next writer, its events unchanged,
/// with an empty <c>usage_days</c>: usage is counted from the first request this build answers.
/// </summary>
public sealed class SchemaElevenMigrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_version_10_journal_is_upgraded_by_the_next_writer_with_its_events_unchanged_and_no_usage_counted()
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
            tamper.DowngradeToVersionTen();
            Assert.False(tamper.HasTable("usage_days"));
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
            Assert.Empty(await reader.ListUsageAsync(null, "0001-01-01", "9999-12-31", Ct));
        }

        using (var tamper = new Tamper(journal))
        {
            Assert.True(tamper.HasTable("usage_days"));
        }

        Assert.True(journal.Verify().IsValid, journal.Verify().Detail);
    }

    private static string Stored(JournalEvent stored) =>
        $"{stored.Seq.Value}:{stored.Type}:{stored.SchemaVersion}:{Convert.ToHexString(stored.Payload.Span)}:{stored.PayloadSha256}:{stored.Hash}";
}
