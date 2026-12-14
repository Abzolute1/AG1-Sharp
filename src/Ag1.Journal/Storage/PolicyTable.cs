using Ag1.Domain.Policy;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>policy</c>, <c>policy_rules</c> and <c>policy_egress</c> projections.</summary>
internal sealed class PolicyTable : IDisposable
{
    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _upsert;
    private readonly SqliteCommand _insertRule;
    private readonly SqliteCommand _deleteRule;
    private readonly SqliteCommand _listRules;
    private readonly SqliteCommand _insertEgress;
    private readonly SqliteCommand _deleteEgress;
    private readonly SqliteCommand _listEgress;

    public PolicyTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT mode, revision, last_seq, hello_required FROM policy WHERE id = 1;", database.Connection);
        _upsert = new SqliteCommand(
            "INSERT INTO policy (id, mode, revision, last_seq, hello_required) VALUES (1, $mode, $revision, $seq, $hello) "
            + "ON CONFLICT (id) DO UPDATE SET mode = $mode, revision = $revision, last_seq = $seq, hello_required = $hello;",
            database.Connection).Declare("$mode", "$revision", "$seq", "$hello");
        _insertRule = new SqliteCommand("INSERT INTO policy_rules (rule_key, added_seq) VALUES ($key, $seq);", database.Connection).Declare("$key", "$seq");
        _deleteRule = new SqliteCommand("DELETE FROM policy_rules WHERE rule_key = $key;", database.Connection).Declare("$key");
        _listRules = new SqliteCommand("SELECT rule_key, added_seq FROM policy_rules ORDER BY rule_key;", database.Connection);
        _insertEgress = new SqliteCommand("INSERT INTO policy_egress (entry_key, added_seq) VALUES ($key, $seq);", database.Connection).Declare("$key", "$seq");
        _deleteEgress = new SqliteCommand("DELETE FROM policy_egress WHERE entry_key = $key;", database.Connection).Declare("$key");
        _listEgress = new SqliteCommand("SELECT entry_key, added_seq FROM policy_egress ORDER BY entry_key;", database.Connection);
    }

    /// <summary>The policy row; null until the first policy event.</summary>
    public PolicyRow? Find()
    {
        using SqliteDataReader reader = _database.Use(_find).ExecuteReader();
        return reader.Read() ? new PolicyRow(reader.GetEnum<SessionMode>(0), reader.GetPolicyRevision(1), reader.GetSeq(2), reader.GetInt64(3) == 1) : null;
    }

    public void Upsert(PolicyRow row) =>
        _database.Use(_upsert)
            .Bind("$mode", row.Mode.ToString())
            .Bind("$revision", row.Revision.Digest)
            .Bind("$seq", row.LastSeq.Value)
            .Bind("$hello", row.HelloRequired ? 1L : 0L)
            .ExecuteNonQuery();

    public void InsertRule(PolicyRuleRow row) =>
        _database.Use(_insertRule).Bind("$key", row.Key).Bind("$seq", row.AddedSeq.Value).ExecuteNonQuery();

    public bool TryDeleteRule(string key) => _database.Use(_deleteRule).Bind("$key", key).ExecuteNonQuery() == 1;

    public List<PolicyRuleRow> ListRules()
    {
        var rows = new List<PolicyRuleRow>();
        using SqliteDataReader reader = _database.Use(_listRules).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new PolicyRuleRow(reader.GetString(0), reader.GetSeq(1)));
        }

        return rows;
    }

    public void InsertEgress(PolicyEgressRow row) =>
        _database.Use(_insertEgress).Bind("$key", row.Key).Bind("$seq", row.AddedSeq.Value).ExecuteNonQuery();

    public bool TryDeleteEgress(string key) => _database.Use(_deleteEgress).Bind("$key", key).ExecuteNonQuery() == 1;

    public List<PolicyEgressRow> ListEgress()
    {
        var rows = new List<PolicyEgressRow>();
        using SqliteDataReader reader = _database.Use(_listEgress).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new PolicyEgressRow(reader.GetString(0), reader.GetSeq(1)));
        }

        return rows;
    }

    /// <summary>The policy row as a list of none or one, for comparing projections.</summary>
    public List<PolicyRow> ListAll() => Find() is { } row ? [row] : [];

    public void Dispose()
    {
        _find.Dispose();
        _upsert.Dispose();
        _insertRule.Dispose();
        _deleteRule.Dispose();
        _listRules.Dispose();
        _insertEgress.Dispose();
        _deleteEgress.Dispose();
        _listEgress.Dispose();
    }
}
