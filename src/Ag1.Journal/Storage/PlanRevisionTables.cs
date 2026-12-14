using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>goal_plan_rules</c> and <c>plan_revisions</c> projections (journal schema 16).</summary>
internal sealed class PlanRevisionTables : IDisposable
{
    private const string Columns = "plan_id, version, plan_digest, reason, revised_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _addRule;
    private readonly SqliteCommand _findRule;
    private readonly SqliteCommand _listRules;
    private readonly SqliteCommand _addRevision;
    private readonly SqliteCommand _latest;
    private readonly SqliteCommand _listRevisions;

    public PlanRevisionTables(JournalDatabase database)
    {
        _database = database;
        _addRule = new SqliteCommand("INSERT INTO goal_plan_rules (goal_id) VALUES ($goal);", database.Connection).Declare("$goal");
        _findRule = new SqliteCommand("SELECT count(*) FROM goal_plan_rules WHERE goal_id = $goal;", database.Connection).Declare("$goal");
        _listRules = new SqliteCommand("SELECT goal_id FROM goal_plan_rules ORDER BY goal_id;", database.Connection);
        _addRevision = new SqliteCommand(
            "INSERT INTO plan_revisions (" + Columns + ") VALUES ($plan, $version, $digest, $reason, $seq);", database.Connection)
            .Declare("$plan", "$version", "$digest", "$reason", "$seq");
        _latest = new SqliteCommand("SELECT coalesce(max(version), 1) FROM plan_revisions WHERE plan_id = $plan;", database.Connection).Declare("$plan");
        _listRevisions = new SqliteCommand("SELECT " + Columns + " FROM plan_revisions ORDER BY plan_id, version;", database.Connection);
    }

    /// <summary>Records that the plans of <paramref name="goal"/> are accepted by rule.</summary>
    public void AcceptByRule(GoalId goal) => _database.Use(_addRule).Bind("$goal", goal).ExecuteNonQuery();

    /// <summary>Whether the plans of <paramref name="goal"/> are accepted by rule.</summary>
    public bool ByRule(GoalId goal) => (long)_database.Use(_findRule).Bind("$goal", goal).ExecuteScalar()! > 0;

    /// <summary>Every goal whose plans are accepted by rule, in order.</summary>
    public List<string> ListRules()
    {
        var goals = new List<string>();
        using SqliteDataReader reader = _database.Use(_listRules).ExecuteReader();
        while (reader.Read())
        {
            goals.Add(reader.GetString(0));
        }

        return goals;
    }

    /// <summary>The plan's latest version: 1 until it is revised.</summary>
    public int Latest(PlanId plan) => (int)(long)_database.Use(_latest).Bind("$plan", plan).ExecuteScalar()!;

    public void Write(PlanRevisionRow row) =>
        _database.Use(_addRevision)
            .Bind("$plan", row.PlanId)
            .Bind("$version", row.Version)
            .Bind("$digest", row.PlanDigest)
            .Bind("$reason", row.Reason)
            .Bind("$seq", row.RevisedSeq.Value)
            .ExecuteNonQuery();

    public List<PlanRevisionRow> ListRevisions()
    {
        var rows = new List<PlanRevisionRow>();
        using SqliteDataReader reader = _database.Use(_listRevisions).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new PlanRevisionRow(reader.GetId<PlanId>(0), reader.GetInt32(1), reader.GetDigest(2), reader.GetString(3), reader.GetSeq(4)));
        }

        return rows;
    }

    public void Dispose()
    {
        _addRule.Dispose();
        _findRule.Dispose();
        _listRules.Dispose();
        _addRevision.Dispose();
        _latest.Dispose();
        _listRevisions.Dispose();
    }
}
