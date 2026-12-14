using System.Diagnostics;
using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;

namespace Ag1.CrashWriter;

/// <summary>
/// A real journal writer in its own process, for the crash tests to kill (design spec AC-1.14). It appends
/// batches according to <see cref="CrashPlan"/> and prints <c>ACK &lt;lastSeq&gt; &lt;iteration&gt;</c> on standard
/// output only after a batch has been acknowledged by the journal. Exit codes: 0 done, 3 journal locked, 64 usage.
/// </summary>
internal static class Program
{
    private const int ExitLocked = 3;
    private const int ExitUsage = 64;

    private static async Task<int> Main(string[] args)
    {
        if (CrashWriterOptions.Parse(args) is not { } options)
        {
            await Console.Error.WriteLineAsync(CrashWriterOptions.Usage);
            return ExitUsage;
        }

        var ids = new UuidV7IdSource(TimeProvider.System);
        long started = TimeProvider.System.GetTimestamp();
        JournalWriter writer;
        try
        {
            writer = await SqliteJournal.OpenWriterAsync(
                options.Directory,
                JournalOptions.ForCurrentProcess("crash-writer"),
                TimeProvider.System,
                ids,
                CancellationToken.None);
        }
        catch (JournalException error) when (error.Code == ErrorCodes.JournalLocked)
        {
            long milliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            await Console.Out.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"LOCKED {milliseconds} {error.Code}"));
            return ExitLocked;
        }

        if (options.ProbeLock)
        {
            await Console.Out.WriteLineAsync("OPENED");
            await writer.DisposeAsync();
            return 0;
        }

        if (options.Unfinished)
        {
            await UnfinishedWork.RunAsync(writer, ids);
            return 0;
        }

        await AppendBatchesAsync(writer, ids, options);
        if (options.ExitClean)
        {
            await writer.DisposeAsync();
        }

        // Without --exit-clean the process ends with the epoch still open, exactly like a crash after the last ACK.
        return 0;
    }

    private static async Task AppendBatchesAsync(JournalWriter writer, UuidV7IdSource ids, CrashWriterOptions options)
    {
        var session = SessionId.New(ids);
        StreamId stream = StreamId.ForSession(session);
        // The policy the journal has before any policy event: approvals count only under the policy's own revision (revision 19, S-P3-24).
        PolicyRevision policy = PolicyDocument.Default.Revision;
        AppendReceipt receipt = await writer.AppendAsync(
            new AppendBatch(stream, StreamVersion.Empty, [EventRegistry.CreateEvent(EventId.New(ids), new SessionCreated(WorkspaceId.New(ids), policy))]),
            CancellationToken.None);
        await Console.Out.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"SESSION {session} {receipt.LastSeq}"));

        for (int iteration = 1; options.Batches == 0 || iteration <= options.Batches; iteration++)
        {
            int size = CrashPlan.BatchSize(options.Seed, iteration);
            NewEvent[] events = new NewEvent[size];
            for (int index = 0; index < size; index++)
            {
                events[index] = EventRegistry.CreateEvent(EventId.New(ids), new SessionWorkspaceMutated());
            }

            receipt = await writer.AppendAsync(new AppendBatch(stream, receipt.NewVersion, events), CancellationToken.None);
            await Console.Out.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"ACK {receipt.LastSeq} {iteration}"));
        }
    }
}
