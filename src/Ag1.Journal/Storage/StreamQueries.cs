using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>
/// Reads that would otherwise walk whole streams with their payloads (audit 2026-12-02, J3, J7, J13): every session for
/// <c>session.list</c> in one statement, and a stream's events of given types only, the types filtered by SQLite on the
/// <c>(stream_id, stream_seq)</c> index so that no other event's payload is read.
/// </summary>
internal sealed class StreamQueries : IDisposable
{
    /// <summary>The most types one read filters by.</summary>
    public const int MaxTypes = 8;

    /// <summary>
    /// Every session with what <c>session.list</c> shows of it. The title's events are looked for among the first 256 of the
    /// stream (<see cref="SessionListRow.TitleWindow"/>) by type, on the stream's index; the types are spelled out as the constants
    /// <see cref="EventTypes.GoalStarted"/> and <see cref="EventTypes.TurnStarted"/> hold, which a test checks.
    /// </summary>
    private const string SessionsSql = """
        SELECT s.session_id, s.workspace_id, s.state, s.tainted, coalesce(s.access, s.mode), last.occurred_utc,
            EXISTS (SELECT 1 FROM turns t WHERE t.session_id = s.session_id AND t.state = 'Open'), g.phase,
            ge.type, ge.schema_ver, ge.payload, te.type, te.schema_ver, te.payload,
            (SELECT lg.phase FROM goals lg WHERE lg.session_id = s.session_id ORDER BY lg.started_seq DESC LIMIT 1),
            g.phase = 'Stalled' AND (g.stall_reason IS NULL OR g.stall_reason = 'BudgetExhausted'),
            g.phase = 'Stalled' AND g.stall_reason = 'BudgetExhausted',
            ie.type, ie.schema_ver, ie.payload
        FROM sessions s
        LEFT JOIN events last ON last.seq = s.last_seq
        LEFT JOIN goals g ON g.goal_id = s.goal_id
        LEFT JOIN events ge ON ge.seq = (SELECT e.seq FROM events e
            WHERE e.stream_id = 'session/' || s.session_id AND e.type = 'goal.started' AND e.stream_seq <= 256 ORDER BY e.stream_seq LIMIT 1)
        LEFT JOIN events te ON te.seq = (SELECT e.seq FROM events e
            WHERE e.stream_id = 'session/' || s.session_id AND e.type = 'turn.started' AND e.stream_seq <= 256 ORDER BY e.stream_seq LIMIT 1)
        LEFT JOIN events ie ON ie.seq = (SELECT e.seq FROM events e
            WHERE e.stream_id = 'session/' || s.session_id AND e.type = 'session.image_created'
                AND e.stream_seq < coalesce(te.stream_seq, 257) ORDER BY e.stream_seq LIMIT 1)
        ORDER BY s.session_id;
        """;

    private const string OfTypes = " FROM events WHERE stream_id = $stream AND type IN ($t0, $t1, $t2, $t3, $t4, $t5, $t6, $t7)";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _sessions;
    private readonly SqliteCommand _forward;
    private readonly SqliteCommand _backward;
    private readonly SqliteCommand _clock;
    private readonly SqliteCommand _lastOfType;

    public StreamQueries(JournalDatabase database)
    {
        _database = database;
        _sessions = new SqliteCommand(SessionsSql, database.Connection);
        _forward = new SqliteCommand("SELECT " + EventTable.Columns + OfTypes + " AND stream_seq > $after ORDER BY stream_seq LIMIT $max;", database.Connection)
            .Declare("$stream", "$after", "$max", "$t0", "$t1", "$t2", "$t3", "$t4", "$t5", "$t6", "$t7");
        _backward = new SqliteCommand("SELECT " + EventTable.Columns + OfTypes + " AND stream_seq < $after ORDER BY stream_seq DESC LIMIT $max;", database.Connection)
            .Declare("$stream", "$after", "$max", "$t0", "$t1", "$t2", "$t3", "$t4", "$t5", "$t6", "$t7");
        _clock = new SqliteCommand("SELECT epoch, type, occurred_utc FROM events WHERE stream_id = $stream AND seq >= $from AND seq < $to ORDER BY seq;", database.Connection)
            .Declare("$stream", "$from", "$to");
        _lastOfType = new SqliteCommand("SELECT coalesce(max(seq), 0) FROM events WHERE stream_id = $stream AND type = $type AND seq < $before;", database.Connection)
            .Declare("$stream", "$type", "$before");
    }

    /// <summary>The seq of the last event of <paramref name="type"/> in <paramref name="stream"/> before <paramref name="beforeSeq"/>; 0 when there is none.</summary>
    public long LastOfType(StreamId stream, string type, long beforeSeq) =>
        Convert.ToInt64(_database.Use(_lastOfType).Bind("$stream", stream.Value).Bind("$type", type).Bind("$before", beforeSeq).ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Every session, as <c>session.list</c> shows it, in the order of their ids.</summary>
    public List<SessionListRow> ListSessions()
    {
        var rows = new List<SessionListRow>();
        using SqliteDataReader reader = _database.Use(_sessions).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new SessionListRow(
                reader.GetId<SessionId>(0),
                reader.GetId<WorkspaceId>(1),
                reader.GetEnum<Ag1.Domain.StateMachines.SessionState>(2),
                reader.GetInt32(3) != 0,
                reader.IsDBNull(4) ? null : reader.GetEnum<SessionMode>(4),
                reader.GetNullableInstant(5),
                reader.GetInt32(6) != 0,
                reader.IsDBNull(7) ? null : reader.GetEnum<GoalPhase>(7),
                Decode(reader, 8) as GoalStarted,
                Decode(reader, 11) as TurnStarted,
                reader.IsDBNull(14) ? null : reader.GetEnum<GoalPhase>(14),
                !reader.IsDBNull(15) && reader.GetInt32(15) != 0,
                !reader.IsDBNull(16) && reader.GetInt32(16) != 0)
            {
                OpeningImage = Decode(reader, 17) as SessionImageCreated,
            });
        }

        return rows;
    }

    /// <summary>
    /// The events of <paramref name="stream"/> after <paramref name="afterStreamSeq"/> whose type is one of <paramref name="types"/>,
    /// at most <paramref name="maxCount"/>, in stream order; with <paramref name="newestFirst"/>, those before it, newest first.
    /// </summary>
    public List<StoredEvent> ReadStreamOfTypes(StreamId stream, IReadOnlyList<string> types, long afterStreamSeq, int maxCount, bool newestFirst = false)
    {
        if (types.Count is 0 or > MaxTypes)
        {
            throw new ArgumentOutOfRangeException(nameof(types), types.Count, $"A read filters by 1 to {MaxTypes} types.");
        }

        SqliteCommand command = _database.Use(newestFirst ? _backward : _forward)
            .Bind("$stream", stream.Value)
            .Bind("$after", newestFirst && afterStreamSeq <= 0 ? long.MaxValue : afterStreamSeq)
            .Bind("$max", maxCount);
        for (int index = 0; index < MaxTypes; index++)
        {
            // An unused slot is NULL, which no type equals.
            command.Parameters["$t" + index.ToString(CultureInfo.InvariantCulture)].Value = index < types.Count ? types[index] : DBNull.Value;
        }

        return EventTable.ReadAll(command);
    }

    /// <summary>
    /// The clock of a goal (plan departure of 2026-12-03): the events of <paramref name="stream"/> from its <c>goal.started</c> at
    /// <paramref name="startedSeq"/> up to, not including, <paramref name="beforeSeq"/>, by type, epoch and stamped time only.
    /// </summary>
    public GoalClock? GoalClock(StreamId stream, long startedSeq, long beforeSeq)
    {
        using SqliteDataReader reader = _database.Use(_clock).Bind("$stream", stream.Value).Bind("$from", startedSeq).Bind("$to", beforeSeq).ExecuteReader();
        GoalClock? clock = null;
        while (reader.Read())
        {
            long epoch = reader.GetInt64(0);
            DateTimeOffset occurred = reader.GetInstant(2);
            if (clock is null)
            {
                clock = new GoalClock(occurred, epoch);
            }
            else
            {
                clock.Step(reader.GetString(1), epoch, occurred);
            }
        }

        return clock;
    }

    public void Dispose()
    {
        _sessions.Dispose();
        _clock.Dispose();
        _lastOfType.Dispose();
        _forward.Dispose();
        _backward.Dispose();
    }

    private static EventPayload? Decode(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : EventRegistry.Decode(reader.GetString(ordinal), reader.GetInt32(ordinal + 1), reader.GetFieldValue<byte[]>(ordinal + 2));
}
