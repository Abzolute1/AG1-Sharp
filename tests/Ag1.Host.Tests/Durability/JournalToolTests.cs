using Ag1.Domain.Ports;
using Ag1.Journal;
using Ag1.JournalTool;
using Ag1.Testing.Manifest;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ag1.Host.Tests.Durability;

/// <summary>
/// <c>ag1s-journal</c>'s commands that write (audit J1, J12): the self-test removes nothing it did not make, and salvage
/// refuses a journal a Host holds, changing nothing.
/// </summary>
public sealed class JournalToolTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_self_test_in_a_directory_leaves_what_is_beside_it_alone()
    {
        string root = TestManifest.CreateFolder("ag1s-selftest-");
        try
        {
            string directory = Path.Combine(root, "run");
            string beside = Directory.CreateDirectory(directory + "-tampered").FullName;
            string mine = Path.Combine(beside, "mine.txt");
            await File.WriteAllTextAsync(mine, "not the self-test's", Ct);

            int exit = await SelfTestCommand.RunAsync(directory, NullLogger.Instance, Ct);

            Assert.Equal(0, exit);
            Assert.True(File.Exists(mine));
            Assert.True(File.Exists(new JournalPaths(directory).Database));
        }
        finally
        {
            TestManifest.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task Salvage_refuses_a_journal_a_host_holds_and_changes_nothing()
    {
        string root = TestManifest.CreateFolder("ag1s-salvage-");
        try
        {
            await using (JournalWriter writer = await SqliteJournal.OpenWriterAsync(root, new JournalOptions(1, "test"), TimeProvider.System, new UuidV7IdSource(TimeProvider.System), Ct))
            {
                Assert.Equal(3, SalvageCommand.Run(root, TimeProvider.System, Ct));
            }

            Assert.False(Directory.Exists(new JournalPaths(root).Backups));
            Assert.True(SqliteJournal.Verify(root, Ct).IsValid);
        }
        finally
        {
            TestManifest.DeleteFolder(root);
        }
    }
}
