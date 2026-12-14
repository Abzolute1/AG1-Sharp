using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Testing;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Perf;

/// <summary>
/// The reads that grew with history (audit 2026-12-02, J3, J7), measured on a journal of 200 sessions and 100,000 events: the
/// reads <c>session.list</c> and <c>task.read</c> made before, done here through the same reader, against the ones they make now.
/// Both answer the same; the timings go to <c>artifacts/perf/J-reads.txt</c>. The bound asserted is loose (the new read at most
/// half the old one's time), as the point is the measurement, not a race.
/// </summary>
[Collection(SerialTiming.Name)]
[Trait(SerialTiming.Trait, SerialTiming.Budget)]
public sealed class ReadGrowthTests
{
    private const int Sessions = 200;
    private const int EventsEach = 500;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Listing_sessions_and_reading_a_task_view_no_longer_grow_with_the_streams()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        var sessions = new List<SessionScript>(Sessions);
        for (int index = 0; index < Sessions; index++)
        {
            SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            sessions.Add(session);
            int written = 1;
            while (written < EventsEach)
            {
                // Mostly other events, with a todo item and a note now and then, as a session's stream holds.
                EventPayload[] batch = [.. Enumerable.Range(0, Math.Min(250, EventsEach - written)).Select(index => index % 50 == 0
                    ? new TodoAdded(TodoItemId.New(journal.Ids), "item " + index.ToString(CultureInfo.InvariantCulture), index)
                    : index % 50 == 1 ? new TaskAdded(TaskEntryId.New(journal.Ids), TaskEntryKind.Decision, "note", [])
                    : (EventPayload)new SessionWorkspaceMutated())];
                await session.AppendAsync(batch);
                written += batch.Length;
            }
        }

        JournalReader reader = writer.Reader;
        Assert.InRange(await reader.CountEventsAsync(Ct), Sessions * EventsEach, (Sessions * EventsEach) + 10);

        // session.list: before, a list and then per session its version, its last event, its first 256 events, its open turn and
        // its goal; now, one query.
        (double before, int listedBefore) = await TimeAsync(() => ListAsBeforeAsync(reader));
        (double now, int listedNow) = await TimeAsync(async () => (await reader.ListSessionSummariesAsync(Ct)).Count);
        Record("session_list_before_ms", before);
        Record("session_list_now_ms", now);
        Assert.Equal(listedBefore, listedNow);
        Assert.True(now * 2 <= before, $"session.list took {now:F1} ms, before {before:F1} ms");

        // task.read after one event: before, the session's whole stream with every payload; now, its projection rows.
        SessionScript last = sessions[^1];
        await last.AppendAsync(new TodoAdded(TodoItemId.New(journal.Ids), "one more", 0));
        (double taskBefore, int todosBefore) = await TimeAsync(() => TodosAsBeforeAsync(reader, last.Stream));
        (double taskNow, int todosNow) = await TimeAsync(async () =>
        {
            int count = (await reader.ListTodoItemsAsync(last.SessionId, Ct)).Count;
            _ = await reader.ListTaskEntriesAsync(last.SessionId, Ct);
            _ = await reader.FindFocusAsync(last.SessionId, Ct);
            _ = await reader.FindActiveGoalAsync(last.SessionId, Ct);
            return count;
        });
        Record("task_read_before_ms", taskBefore);
        Record("task_read_now_ms", taskNow);
        Assert.Equal(todosBefore, todosNow);
        Assert.True(taskNow * 2 <= taskBefore, $"task.read took {taskNow:F2} ms, before {taskBefore:F2} ms");
    }

    /// <summary>The reads <c>session.list</c> made before J7, for every session; the count of sessions.</summary>
    private static async Task<int> ListAsBeforeAsync(JournalReader reader)
    {
        IReadOnlyList<SessionRow> rows = await reader.ListSessionsAsync(Ct);
        foreach (SessionRow row in rows)
        {
            StreamId stream = StreamId.ForSession(row.SessionId);
            StreamVersion version = await reader.GetStreamVersionAsync(stream, Ct);
            _ = await reader.ReadStreamAsync(stream, new StreamVersion(version.Value - 1), 1, Ct);
            foreach (JournalEvent stored in await reader.ReadStreamAsync(stream, StreamVersion.Empty, SessionListRow.TitleWindow, Ct))
            {
                _ = EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span);
            }

            _ = await reader.FindOpenTurnAsync(row.SessionId, Ct);
            _ = await reader.FindActiveGoalAsync(row.SessionId, Ct);
        }

        return rows.Count;
    }

    /// <summary>The read <c>task.read</c> made before J3: the whole stream, the task and todo events decoded; the count of items.</summary>
    private static async Task<int> TodosAsBeforeAsync(JournalReader reader, StreamId stream)
    {
        var items = new HashSet<TodoItemId>();
        StreamVersion after = StreamVersion.Empty;
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await reader.ReadStreamAsync(stream, after, 512, Ct);
            foreach (JournalEvent stored in page)
            {
                after = new StreamVersion(stored.StreamSeq);
                if ((stored.Type.StartsWith("task.", StringComparison.Ordinal) || stored.Type.StartsWith("todo.", StringComparison.Ordinal))
                    && EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span) is TodoAdded added)
                {
                    items.Add(added.ItemId);
                }
            }

            if (page.Count < 512)
            {
                return items.Count;
            }
        }
    }

    /// <summary>The fastest of five runs, in milliseconds, after one to warm up; and what the read returned.</summary>
    private static async Task<(double Milliseconds, int Result)> TimeAsync(Func<Task<int>> read)
    {
        int result = await read();
        double best = double.MaxValue;
        for (int run = 0; run < 5; run++)
        {
            long started = TimeProvider.System.GetTimestamp();
            result = await read();
            best = Math.Min(best, TimeProvider.System.GetElapsedTime(started).TotalMilliseconds);
        }

        return (best, result);
    }

    private static void Record(string name, double value)
    {
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "perf");
        Directory.CreateDirectory(directory);
        File.AppendAllText(Path.Combine(directory, "J-reads.txt"), string.Create(CultureInfo.InvariantCulture, $"{name}={value:F3}\n"));
        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{name}={value:F3}"));
    }
}
