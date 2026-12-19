using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// An upgrade of the schema is never the first thing that touches a journal (audit J9): the file is checked first, and a
/// copy an older build can open again is taken before it changes; the newest three copies are kept.
/// </summary>
public sealed class UpgradeBackupTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(9)]
    [InlineData(18)]
    [InlineData(19)]
    public async Task A_writer_copies_the_journal_before_it_upgrades_the_schema(int previous)
    {
        using TempJournal journal = TempJournal.Create();
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        }

        if (previous == 9)
        {
            using var tamper = new Tamper(journal);
            tamper.DowngradeToVersionNine();
        }
        else
        {
            // Versions 18 to 20 share their tables. A new event format also requires a backup.
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = journal.Paths.Database, Pooling = false }.ToString());
            await connection.OpenAsync(Ct);
            using var command = previous == 19
                ? new SqliteCommand("PRAGMA user_version = 19; UPDATE meta SET value = '19' WHERE key = 'schema_version';", connection)
                : new SqliteCommand("PRAGMA user_version = 18; UPDATE meta SET value = '18' WHERE key = 'schema_version';", connection);
            await command.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal(ErrorCodes.JournalSchemaTooOld, journal.Verify().FailureCode);

        JournalHead head = await JournalAssert.HeadAsync(journal);

        JournalUpgrade? upgrade;
        await using (JournalWriter upgraded = await journal.OpenWriterAsync())
        {
            Assert.Equal(new Epoch(2), upgraded.Epoch);
            upgrade = upgraded.Upgrade;
        }

        JournalUpgrade? unchanged;
        await using (JournalWriter again = await journal.OpenWriterAsync())
        {
            unchanged = again.Upgrade;
        }

        string copy = Assert.Single(Directory.GetFiles(journal.Paths.Backups));
        Assert.Matches(@"journal-\d{8}T\d{13}Z-v(9|18|19)\.db$", copy);
        Assert.EndsWith(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"-v{previous}.db"), copy, StringComparison.Ordinal);
        Assert.Equal(new JournalUpgrade(previous, 20, copy), upgrade);
        Assert.Null(unchanged);
        Assert.Equal((long)previous, UserVersion(copy));
        Assert.Equal(head.Seq.Value, LastSeq(copy));
        Assert.True(journal.Verify().IsValid, journal.Verify().Detail);
    }

    [Fact]
    public async Task A_damaged_journal_is_neither_copied_nor_upgraded()
    {
        using TempJournal journal = TempJournal.Create();
        await (await journal.OpenWriterAsync()).DisposeAsync();
        using (var tamper = new Tamper(journal))
        {
            tamper.DowngradeToVersionNine();
        }

        PageDamage.BreakRootPage(journal, "memory_docs");

        JournalException refused = await Assert.ThrowsAsync<JournalException>(() => journal.OpenWriterAsync());

        Assert.Equal(ErrorCodes.QuickCheckFailed, refused.Code);
        Assert.Equal(9L, UserVersion(journal.Paths.Database));
        Assert.False(Directory.Exists(journal.Paths.Backups));
    }

    [Fact]
    public async Task Only_the_newest_three_copies_are_kept_and_nothing_else_in_the_folder_is_touched()
    {
        using TempJournal journal = TempJournal.Create();
        await (await journal.OpenWriterAsync()).DisposeAsync();
        Directory.CreateDirectory(journal.Paths.Backups);
        string[] older = ["journal-20250101T0000000000000Z-v5.db", "journal-20250201T0000000000000Z-v6.db", "journal-20250301T0000000000000Z-v7.db"];
        foreach (string name in older)
        {
            await File.WriteAllTextAsync(Path.Combine(journal.Paths.Backups, name), "an older copy", Ct);
        }

        string other = Path.Combine(journal.Paths.Backups, "damaged-20250401T0000000000000Z.db");
        await File.WriteAllTextAsync(other, "kept by salvage", Ct);
        using (var tamper = new Tamper(journal))
        {
            tamper.DowngradeToVersionNine();
        }

        await (await journal.OpenWriterAsync()).DisposeAsync();

        string[] kept = [.. Directory.GetFiles(journal.Paths.Backups, "journal-*").Select(static path => Path.GetFileName(path)).Order(StringComparer.Ordinal)];
        Assert.Equal(3, kept.Length);
        Assert.Equal(older[1..], kept[..2]);
        Assert.EndsWith("-v9.db", kept[2], StringComparison.Ordinal);
        Assert.True(File.Exists(other));
    }

    private static long UserVersion(string database)
    {
        using SqliteConnection connection = Open(database);
        using var command = new SqliteCommand("PRAGMA user_version;", connection);
        return (long)command.ExecuteScalar()!;
    }

    private static long LastSeq(string database)
    {
        using SqliteConnection connection = Open(database);
        using var command = new SqliteCommand("SELECT max(seq) FROM events;", connection);
        return (long)command.ExecuteScalar()!;
    }

    private static SqliteConnection Open(string database)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }
}
