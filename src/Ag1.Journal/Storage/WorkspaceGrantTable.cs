using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>workspace_grants</c> projection.</summary>
internal sealed class WorkspaceGrantTable : IDisposable
{
    private const string Columns =
        "workspace_id, root_path, volume_serial, file_id, read_sid, write_sid, profile_name, pre_grant_sddl, state, granted_seq, revoked_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _revoke;
    private readonly SqliteCommand _listAll;
    private readonly SqliteCommand _listActive;

    public WorkspaceGrantTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM workspace_grants WHERE workspace_id = $id;", database.Connection).Declare("$id");
        _insert = new SqliteCommand(
            "INSERT INTO workspace_grants (" + Columns + ") VALUES ($id, $root, $volume, $file, $read, $write, $profile, $sddl, 'Active', $seq, NULL);",
            database.Connection).Declare("$id", "$root", "$volume", "$file", "$read", "$write", "$profile", "$sddl", "$seq");
        _revoke = new SqliteCommand(
            "UPDATE workspace_grants SET state = 'Revoked', revoked_seq = $seq WHERE workspace_id = $id AND state = 'Active';",
            database.Connection).Declare("$id", "$seq");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM workspace_grants ORDER BY workspace_id;", database.Connection);
        _listActive = new SqliteCommand(
            "SELECT " + Columns + " FROM workspace_grants WHERE state = 'Active' ORDER BY workspace_id;",
            database.Connection);
    }

    public WorkspaceGrantRow? Find(WorkspaceId id)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", id).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Insert(WorkspaceGrantRow row) =>
        _database.Use(_insert)
            .Bind("$id", row.WorkspaceId)
            .Bind("$root", row.RootPath)
            .Bind("$volume", row.VolumeSerial)
            .Bind("$file", row.FileId)
            .Bind("$read", row.ReadSid)
            .Bind("$write", row.WriteSid)
            .Bind("$profile", row.ProfileName)
            .Bind("$sddl", row.PreGrantSddl)
            .Bind("$seq", row.GrantedSeq.Value)
            .ExecuteNonQuery();

    /// <summary>Marks an active grant revoked; false when the workspace has no active grant.</summary>
    public bool TryRevoke(WorkspaceId id, Seq seq) =>
        _database.Use(_revoke).Bind("$id", id).Bind("$seq", seq.Value).ExecuteNonQuery() == 1;

    public List<WorkspaceGrantRow> ListAll() => ReadAll(_listAll);

    public List<WorkspaceGrantRow> ListActive() => ReadAll(_listActive);

    public void Dispose()
    {
        _find.Dispose();
        _insert.Dispose();
        _revoke.Dispose();
        _listAll.Dispose();
        _listActive.Dispose();
    }

    private List<WorkspaceGrantRow> ReadAll(SqliteCommand command)
    {
        var rows = new List<WorkspaceGrantRow>();
        using SqliteDataReader reader = _database.Use(command).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static WorkspaceGrantRow Map(SqliteDataReader reader) => new(
        reader.GetId<WorkspaceId>(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetString(4),
        reader.GetString(5),
        reader.GetString(6),
        reader.GetString(7),
        reader.GetEnum<GrantState>(8),
        reader.GetSeq(9),
        reader.GetNullableSeq(10));
}
