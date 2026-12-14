using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>toolchain_grants</c> projection. A directory has one row, re-used when it is granted again.</summary>
internal sealed class ToolchainGrantTable : IDisposable
{
    private const string Columns = "path, workspace_id, capability_sid, pre_grant_sddl, state, granted_seq, revoked_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _grant;
    private readonly SqliteCommand _revoke;
    private readonly SqliteCommand _listAll;
    private readonly SqliteCommand _listActive;

    public ToolchainGrantTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM toolchain_grants WHERE path = $path;", database.Connection).Declare("$path");
        _grant = new SqliteCommand(
            "INSERT INTO toolchain_grants (" + Columns + ") VALUES ($path, $workspace, $sid, $sddl, 'Active', $seq, NULL) "
            + "ON CONFLICT (path) DO UPDATE SET workspace_id = excluded.workspace_id, capability_sid = excluded.capability_sid, "
            + "pre_grant_sddl = excluded.pre_grant_sddl, state = 'Active', granted_seq = excluded.granted_seq, revoked_seq = NULL "
            + "WHERE toolchain_grants.state = 'Revoked';",
            database.Connection).Declare("$path", "$workspace", "$sid", "$sddl", "$seq");
        _revoke = new SqliteCommand(
            "UPDATE toolchain_grants SET state = 'Revoked', revoked_seq = $seq WHERE path = $path AND state = 'Active';",
            database.Connection).Declare("$path", "$seq");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM toolchain_grants ORDER BY path;", database.Connection);
        _listActive = new SqliteCommand("SELECT " + Columns + " FROM toolchain_grants WHERE state = 'Active' ORDER BY path;", database.Connection);
    }

    public ToolchainGrantRow? Find(string path)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$path", path).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>Records an active grant for the path; false when the path already has one.</summary>
    public bool TryGrant(ToolchainGrantRow row) =>
        _database.Use(_grant)
            .Bind("$path", row.Path)
            .Bind("$workspace", row.WorkspaceId)
            .Bind("$sid", row.CapabilitySid)
            .Bind("$sddl", row.PreGrantSddl)
            .Bind("$seq", row.GrantedSeq.Value)
            .ExecuteNonQuery() == 1;

    /// <summary>Marks an active grant revoked; false when the path has no active grant.</summary>
    public bool TryRevoke(string path, Seq seq) =>
        _database.Use(_revoke).Bind("$path", path).Bind("$seq", seq.Value).ExecuteNonQuery() == 1;

    public List<ToolchainGrantRow> ListAll() => ReadAll(_listAll);

    public List<ToolchainGrantRow> ListActive() => ReadAll(_listActive);

    public void Dispose()
    {
        _find.Dispose();
        _grant.Dispose();
        _revoke.Dispose();
        _listAll.Dispose();
        _listActive.Dispose();
    }

    private List<ToolchainGrantRow> ReadAll(SqliteCommand command)
    {
        var rows = new List<ToolchainGrantRow>();
        using SqliteDataReader reader = _database.Use(command).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static ToolchainGrantRow Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetId<WorkspaceId>(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetEnum<GrantState>(4),
        reader.GetSeq(5),
        reader.GetNullableSeq(6));
}
