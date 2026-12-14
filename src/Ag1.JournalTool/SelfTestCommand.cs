using System.CommandLine;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using EventId = Ag1.Domain.Ids.EventId;

namespace Ag1.JournalTool;

/// <summary>
/// <c>selftest [--dir &lt;d&gt;]</c>: creates a journal, appends 1,000 events, closes, reopens, verifies, then
/// alters one payload byte in a copy and confirms that verification rejects the copy. Exit 0 when every step
/// behaved as expected. The copy is made in a new temporary directory, never beside <c>--dir</c> (audit J12).
/// </summary>
internal static class SelfTestCommand
{
    private const int EventCount = 1_000;
    private const int BatchSize = 100;
    private const long TamperedSeq = 500;

    public static Command Create(Option<bool> verbose)
    {
        var directory = new Option<string?>("--dir") { Description = "An empty or absent directory to use; a temporary one is used and removed when omitted." };
        var command = new Command("selftest", "Create a journal, verify it, tamper with a copy and confirm the tampering is detected.");
        command.Options.Add(directory);
        command.SetAction((parseResult, cancellationToken) => RunAsync(
            parseResult.GetValue(directory),
            new StderrLogger(parseResult.GetValue(verbose)),
            cancellationToken));
        return command;
    }

    /// <summary>
    /// Runs the self-test in <paramref name="requested"/>, or in a temporary directory it removes. The tampered copy always
    /// goes to a new temporary directory of its own, which is the only other thing it removes (audit J12).
    /// </summary>
    internal static async Task<int> RunAsync(string? requested, ILogger logger, CancellationToken cancellationToken)
    {
        bool temporary = requested is null;
        string directory = Path.GetFullPath(requested ?? Directory.CreateTempSubdirectory("ag1s-selftest-").FullName);
        if (!temporary && Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
        {
            await Console.Error.WriteLineAsync($"'{directory}' is not empty; the self-test only writes to a directory it creates.");
            return ExitCodes.Failure;
        }

        string copy = Directory.CreateTempSubdirectory("ag1s-selftest-tampered-").FullName;
        try
        {
            bool passed = await RunStepsAsync(directory, copy, logger, cancellationToken).ConfigureAwait(false);
            await Console.Out.WriteLineAsync(passed ? "selftest: PASS" : "selftest: FAIL").ConfigureAwait(false);
            return passed ? ExitCodes.Success : ExitCodes.Failure;
        }
        catch (Ag1Exception error)
        {
            await Console.Error.WriteLineAsync($"selftest: FAIL ({error.Code}: {error.Message})");
            return ExitCodes.Failure;
        }
        finally
        {
            DeleteIfPresent(copy);
            if (temporary)
            {
                DeleteIfPresent(directory);
            }
        }
    }

    private static async Task<bool> RunStepsAsync(string directory, string copy, ILogger logger, CancellationToken cancellationToken)
    {
        var ids = new UuidV7IdSource(TimeProvider.System);
        JournalOptions options = JournalOptions.ForCurrentProcess("ag1s-journal selftest");

        ToolLog.SelfTestStep(logger, "create and append");
        await AppendEventsAsync(directory, options, ids, cancellationToken).ConfigureAwait(false);

        ToolLog.SelfTestStep(logger, "reopen");
        JournalWriter reopened = await SqliteJournal.OpenWriterAsync(directory, options, TimeProvider.System, ids, cancellationToken).ConfigureAwait(false);
        // An idle session has nothing to recover and stays active (plan revision 145): recovery suspends none.
        bool recovered = reopened.Epoch == new Epoch(2) && reopened.Recovery.SessionsSuspended == 0;
        await reopened.DisposeAsync().ConfigureAwait(false);

        ToolLog.SelfTestStep(logger, "verify");
        JournalVerification original = SqliteJournal.Verify(directory, cancellationToken);
        bool originalValid = original.IsValid && original.EventCount >= EventCount;

        ToolLog.SelfTestStep(logger, "tamper with a copy and verify it");
        var source = new JournalPaths(directory);
        var target = new JournalPaths(copy);
        File.Copy(source.Database, target.Database);
        FlipPayloadByte(target.Database);
        JournalVerification tampered = SqliteJournal.Verify(copy, cancellationToken);
        bool tamperDetected = !tampered.IsValid
            && tampered.FailureCode == ErrorCodes.HashChainBroken
            && tampered.FirstBadSeq == new Seq(TamperedSeq);

        Report("appended and reopened", recovered, "epoch 2, the idle session left active by recovery");
        Report("verify original", originalValid, $"{original.EventCount} events");
        Report("verify tampered copy", tamperDetected, $"rejected at sequence {tampered.FirstBadSeq}, {tampered.FailureCode}");
        return recovered && originalValid && tamperDetected;
    }

    private static void Report(string step, bool ok, string detail) =>
        Console.Out.WriteLine($"{step + ":",-23}{(ok ? "ok" : "FAILED")} ({detail})");

    private static async Task AppendEventsAsync(string directory, JournalOptions options, UuidV7IdSource ids, CancellationToken cancellationToken)
    {
        JournalWriter writer = await SqliteJournal.OpenWriterAsync(directory, options, TimeProvider.System, ids, cancellationToken).ConfigureAwait(false);
        await using (writer.ConfigureAwait(false))
        {
            StreamId stream = StreamId.ForSession(SessionId.New(ids));
            var policy = new PolicyRevision(Sha256Digest.Compute("selftest policy"u8));
            AppendReceipt receipt = await writer.AppendAsync(
                new AppendBatch(stream, StreamVersion.Empty, [EventRegistry.CreateEvent(EventId.New(ids), new SessionCreated(WorkspaceId.New(ids), policy))]),
                cancellationToken).ConfigureAwait(false);
            for (int appended = 0; appended < EventCount; appended += BatchSize)
            {
                NewEvent[] batch = new NewEvent[BatchSize];
                for (int index = 0; index < batch.Length; index++)
                {
                    batch[index] = EventRegistry.CreateEvent(EventId.New(ids), new SessionWorkspaceMutated());
                }

                receipt = await writer.AppendAsync(new AppendBatch(stream, receipt.NewVersion, batch), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Changes one bit of one stored payload, the way a disk fault or a manual edit would.</summary>
    private static void FlipPayloadByte(string database)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        connection.Open();
        byte[] payload;
        using (var read = new SqliteCommand("SELECT payload FROM events WHERE seq = $seq;", connection))
        {
            read.Parameters.AddWithValue("$seq", TamperedSeq);
            payload = (byte[])read.ExecuteScalar()!;
        }

        payload[0] ^= 0x01;
        using var write = new SqliteCommand("UPDATE events SET payload = $payload WHERE seq = $seq;", connection);
        write.Parameters.AddWithValue("$payload", payload);
        write.Parameters.AddWithValue("$seq", TamperedSeq);
        write.ExecuteNonQuery();
    }

    private static void DeleteIfPresent(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
