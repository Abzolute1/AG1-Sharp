using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>plans</c> projection.</summary>
internal sealed class PlanTable : IDisposable
{
    private const string Columns = "plan_id, goal_id, op_id, plan_digest, state, reason, submitted_seq, decided_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _upsert;
    private readonly SqliteCommand _listGoal;
    private readonly SqliteCommand _listAll;

    public PlanTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM plans WHERE plan_id = $id;", database.Connection).Declare("$id");
        _upsert = new SqliteCommand(
            "INSERT INTO plans (" + Columns + ") VALUES ($id, $goal, $op, $digest, $state, $reason, $submitted, $decided) "
            + "ON CONFLICT (plan_id) DO UPDATE SET state = excluded.state, reason = excluded.reason, decided_seq = excluded.decided_seq;",
            database.Connection).Declare("$id", "$goal", "$op", "$digest", "$state", "$reason", "$submitted", "$decided");
        _listGoal = new SqliteCommand("SELECT " + Columns + " FROM plans WHERE goal_id = $goal ORDER BY submitted_seq;", database.Connection).Declare("$goal");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM plans ORDER BY plan_id;", database.Connection);
    }

    public PlanRow? Find(PlanId planId)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", planId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Write(PlanRow row) =>
        _database.Use(_upsert)
            .Bind("$id", row.PlanId)
            .Bind("$goal", row.GoalId)
            .Bind("$op", row.OperationId)
            .Bind("$digest", row.PlanDigest)
            .Bind("$state", row.State.ToString())
            .Bind("$reason", row.Reason)
            .Bind("$submitted", row.SubmittedSeq.Value)
            .Bind("$decided", row.DecidedSeq?.Value)
            .ExecuteNonQuery();

    public List<PlanRow> ListGoal(GoalId goalId) => Read(_database.Use(_listGoal).Bind("$goal", goalId));

    public List<PlanRow> ListAll() => Read(_database.Use(_listAll));

    public void Dispose()
    {
        _find.Dispose();
        _upsert.Dispose();
        _listGoal.Dispose();
        _listAll.Dispose();
    }

    private static List<PlanRow> Read(SqliteCommand command)
    {
        var rows = new List<PlanRow>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static PlanRow Map(SqliteDataReader reader) => new(
        reader.GetId<PlanId>(0),
        reader.GetId<GoalId>(1),
        reader.GetId<OperationId>(2),
        reader.GetDigest(3),
        reader.GetEnum<PlanState>(4),
        reader.GetNullableString(5),
        reader.GetSeq(6),
        reader.GetNullableSeq(7));
}
