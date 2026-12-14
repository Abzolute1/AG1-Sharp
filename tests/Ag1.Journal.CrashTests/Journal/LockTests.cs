using System.Globalization;
using Ag1.Domain.Ports;
using Ag1.Journal.CrashTests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.CrashTests.Journal;

/// <summary>
/// The single-writer lock across processes (AC-1.17): a second process opening the same journal for writing
/// fails with <c>JournalLocked</c> within one second, and gets the journal once the first writer is gone.
/// </summary>
public sealed class LockTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_second_process_fails_with_journal_locked_within_a_second()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        JournalHead before;
        await using (JournalReader reader = journal.OpenReader())
        {
            before = await reader.GetHeadAsync(Ct);
        }

        using CrashWriterProcess second = CrashWriterProcess.Start("--dir", journal.Directory, "--probe-lock");
        await second.DrainAsync();

        Assert.Equal(3, second.ExitCode);
        string[] parts = Assert.Single(second.OtherLines).Split(' ');
        Assert.Equal("LOCKED", parts[0]);
        Assert.Equal("AG1-JRN-001", parts[2]);
        Assert.True(long.Parse(parts[1], CultureInfo.InvariantCulture) < 1_000, $"the open attempt took {parts[1]} ms");
        await using JournalReader after = journal.OpenReader();
        Assert.Equal(before, await after.GetHeadAsync(Ct));
    }

    [Fact]
    public async Task Another_process_opens_the_journal_once_the_writer_has_closed()
    {
        using TempJournal journal = TempJournal.Create();
        await (await journal.OpenWriterAsync()).DisposeAsync();

        using CrashWriterProcess second = CrashWriterProcess.Start("--dir", journal.Directory, "--probe-lock");
        await second.DrainAsync();

        Assert.Equal(0, second.ExitCode);
        Assert.Equal("OPENED", Assert.Single(second.OtherLines));
        Assert.True(journal.Verify().IsValid);
    }

    [Fact]
    public async Task A_killed_writer_does_not_leave_the_journal_locked()
    {
        using TempJournal journal = TempJournal.Create();
        using (CrashWriterProcess writer = CrashWriterProcess.Start("--dir", journal.Directory, "--seed", "3"))
        {
            Assert.True(await writer.ReadAcknowledgementsAsync(3));
            await writer.KillAsync();
        }

        using CrashWriterProcess second = CrashWriterProcess.Start("--dir", journal.Directory, "--probe-lock");
        await second.DrainAsync();

        Assert.Equal(0, second.ExitCode);
    }

    [Fact]
    public async Task Unknown_arguments_are_a_usage_error()
    {
        using CrashWriterProcess process = CrashWriterProcess.Start("--nonsense");
        await process.DrainAsync();

        Assert.Equal(64, process.ExitCode);
        Assert.Contains("usage:", await process.ReadErrorAsync(), StringComparison.Ordinal);
    }
}
