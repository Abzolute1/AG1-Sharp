using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// Journal schema version 10 (plan revision 124, design notes H3): a version 9 journal is upgraded by
/// the next writer, its events unchanged, and its approvals then accept the subject <c>host.uninstall</c>.
/// </summary>
public sealed class SchemaTenMigrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_version_9_journal_is_upgraded_by_the_next_writer_with_its_events_unchanged_and_the_uninstall_subject_allowed()
    {
        // Plan revision 124, design notes H3: version 10 adds the approval subject host.uninstall.
        using TempJournal journal = TempJournal.Create();
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            SessionScript script = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            OperationId operation = await script.ProposeAsync();
            await script.AppendAsync(new OpDenied(operation, "PolicyDenied"));
        }

        using (var tamper = new Tamper(journal))
        {
            tamper.DowngradeToVersionNine();
            Assert.DoesNotContain("host.uninstall", tamper.TableSql("approvals"), StringComparison.Ordinal);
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
            Assert.Contains("'host.uninstall'", tamper.TableSql("approvals"), StringComparison.Ordinal);
        }

        Assert.True(journal.Verify().IsValid, journal.Verify().Detail);
    }

    private static string Stored(JournalEvent stored) =>
        $"{stored.Seq.Value}:{stored.Type}:{stored.SchemaVersion}:{Convert.ToHexString(stored.Payload.Span)}:{stored.PayloadSha256}:{stored.Hash}";
}
