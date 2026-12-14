using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>budget_entries</c> projection, and sums what a goal has spent.</summary>
internal sealed class BudgetTable : IDisposable
{
    private const string Columns = "reservation_id, goal_id, class, kind, op_id, turn_id, reserved_tokens, state, settled_tokens, reserved_seq, closed_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _upsert;
    private readonly SqliteCommand _spend;
    private readonly SqliteCommand _unresolved;
    private readonly SqliteCommand _listReserved;
    private readonly SqliteCommand _listGoal;
    private readonly SqliteCommand _listAll;

    public BudgetTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM budget_entries WHERE reservation_id = $id;", database.Connection).Declare("$id");
        _upsert = new SqliteCommand(
            "INSERT INTO budget_entries (" + Columns + ") VALUES ($id, $goal, $class, $kind, $op, $turn, $reserved, $state, $settled, $reservedSeq, $closed) "
            + "ON CONFLICT (reservation_id) DO UPDATE SET state = excluded.state, settled_tokens = excluded.settled_tokens, closed_seq = excluded.closed_seq;",
            database.Connection).Declare("$id", "$goal", "$class", "$kind", "$op", "$turn", "$reserved", "$state", "$settled", "$reservedSeq", "$closed");

        // Charged: what the provider reported for a settled request, and the whole reservation otherwise. Nothing is refunded.
        _spend = new SqliteCommand(
            "SELECT COALESCE(SUM(CASE WHEN state = 'Settled' THEN settled_tokens ELSE reserved_tokens END), 0), "
            + "COALESCE(SUM(CASE WHEN kind = 'ToolCall' THEN 1 ELSE 0 END), 0), COALESCE(SUM(CASE WHEN kind = 'ModelRequest' THEN 1 ELSE 0 END), 0) "
            + "FROM budget_entries WHERE goal_id = $goal AND ($normal = 0 OR class = 'Normal');",
            database.Connection).Declare("$goal", "$normal");
        _unresolved = new SqliteCommand("SELECT count(*) FROM budget_entries WHERE goal_id = $goal AND state = 'Unresolved';", database.Connection).Declare("$goal");
        _listReserved = new SqliteCommand("SELECT " + Columns + " FROM budget_entries WHERE state = 'Reserved' ORDER BY reservation_id;", database.Connection);
        _listGoal = new SqliteCommand("SELECT " + Columns + " FROM budget_entries WHERE goal_id = $goal ORDER BY reserved_seq;", database.Connection).Declare("$goal");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM budget_entries ORDER BY reservation_id;", database.Connection);
    }

    public BudgetEntryRow? Find(ReservationId reservationId)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", reservationId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Write(BudgetEntryRow row) =>
        _database.Use(_upsert)
            .Bind("$id", row.ReservationId)
            .Bind("$goal", row.GoalId)
            .Bind("$class", row.Class.ToString())
            .Bind("$kind", row.Kind.ToString())
            .Bind("$op", row.OperationId is { } operation ? TypedId.Format(operation) : null)
            .Bind("$turn", row.TurnId is { } turn ? TypedId.Format(turn) : null)
            .Bind("$reserved", row.ReservedTokens)
            .Bind("$state", StateText(row.State))
            .Bind("$settled", row.SettledTokens)
            .Bind("$reservedSeq", row.ReservedSeq.Value)
            .Bind("$closed", row.ClosedSeq?.Value)
            .ExecuteNonQuery();

    /// <summary>What the goal has spent: tokens charged, tool calls and model requests, of every class or of ordinary work only.</summary>
    public (long Tokens, long ToolCalls, long ModelRequests) Spent(GoalId goalId, bool normalOnly)
    {
        using SqliteDataReader reader = _database.Use(_spend).Bind("$goal", goalId).Bind("$normal", normalOnly ? 1 : 0).ExecuteReader();
        reader.Read();
        return (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
    }

    /// <summary>How many of the goal's reservations are unresolved and not yet reviewed.</summary>
    public int CountUnresolved(GoalId goalId) => (int)(long)_database.Use(_unresolved).Bind("$goal", goalId).ExecuteScalar()!;

    /// <summary>Every reservation that was never settled: what recovery leaves unresolved.</summary>
    public List<BudgetEntryRow> ListReserved() => Read(_database.Use(_listReserved));

    public List<BudgetEntryRow> ListGoal(GoalId goalId) => Read(_database.Use(_listGoal).Bind("$goal", goalId));

    public List<BudgetEntryRow> ListAll() => Read(_database.Use(_listAll));

    public void Dispose()
    {
        _find.Dispose();
        _upsert.Dispose();
        _spend.Dispose();
        _unresolved.Dispose();
        _listReserved.Dispose();
        _listGoal.Dispose();
        _listAll.Dispose();
    }

    private static List<BudgetEntryRow> Read(SqliteCommand command)
    {
        var rows = new List<BudgetEntryRow>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    /// <summary>The stored name of a state: the schema's vocabulary, in which a held reservation is <c>Reserved</c>.</summary>
    private static string StateText(BudgetState state) => state == BudgetState.Held ? "Reserved" : state.ToString();

    private static BudgetState ParseState(string text) => text switch
    {
        "Reserved" => BudgetState.Held,
        "Settled" => BudgetState.Settled,
        "Unresolved" => BudgetState.Unresolved,
        "Reviewed" => BudgetState.Reviewed,
        _ => throw new InvalidDataException($"Unknown reservation state '{text}'."),
    };

    private static BudgetEntryRow Map(SqliteDataReader reader) => new(
        reader.GetId<ReservationId>(0),
        reader.GetId<GoalId>(1),
        reader.GetEnum<BudgetClass>(2),
        reader.GetEnum<BudgetKind>(3),
        reader.IsDBNull(4) ? null : reader.GetId<OperationId>(4),
        reader.IsDBNull(5) ? null : reader.GetId<TurnId>(5),
        reader.GetInt64(6),
        ParseState(reader.GetString(7)),
        reader.IsDBNull(8) ? null : reader.GetInt64(8),
        reader.GetSeq(9),
        reader.GetNullableSeq(10));
}
