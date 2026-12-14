using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>epochs</c> table.</summary>
internal sealed class EpochTable : IDisposable
{
    private const string Columns = "epoch, state, opened_utc, closed_utc, host_pid, host_version, first_seq, last_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _end;
    private readonly SqliteCommand _listAll;

    public EpochTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM epochs WHERE epoch = $epoch;", database.Connection).Declare("$epoch");
        _insert = new SqliteCommand(
            "INSERT INTO epochs (" + Columns + ") VALUES ($epoch, 'Open', $opened, NULL, $pid, $version, $first, NULL);",
            database.Connection).Declare("$epoch", "$opened", "$pid", "$version", "$first");
        _end = new SqliteCommand(
            "UPDATE epochs SET state = $state, closed_utc = $closed, last_seq = $last WHERE epoch = $epoch AND state = 'Open';",
            database.Connection).Declare("$epoch", "$state", "$closed", "$last");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM epochs ORDER BY epoch;", database.Connection);
    }

    public EpochRow? Find(Epoch epoch)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$epoch", epoch.Value).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void InsertOpen(Epoch epoch, DateTimeOffset openedUtc, int hostPid, string hostVersion, Seq firstSeq) =>
        _database.Use(_insert)
            .Bind("$epoch", epoch.Value)
            .Bind("$opened", openedUtc)
            .Bind("$pid", hostPid)
            .Bind("$version", hostVersion)
            .Bind("$first", firstSeq.Value)
            .ExecuteNonQuery();

    /// <summary>Ends an open epoch as <c>Closed</c> or <c>Fenced</c>. Returns false when the epoch was not open.</summary>
    public bool TryEnd(Epoch epoch, EpochState state, DateTimeOffset closedUtc, Seq lastSeq) =>
        _database.Use(_end)
            .Bind("$epoch", epoch.Value)
            .Bind("$state", state.ToString())
            .Bind("$closed", closedUtc)
            .Bind("$last", lastSeq.Value)
            .ExecuteNonQuery() == 1;

    public List<EpochRow> ListAll()
    {
        var rows = new List<EpochRow>();
        using SqliteDataReader reader = _database.Use(_listAll).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    public void Dispose()
    {
        _find.Dispose();
        _insert.Dispose();
        _end.Dispose();
        _listAll.Dispose();
    }

    private static EpochRow Map(SqliteDataReader reader) => new(
        reader.GetEpoch(0),
        reader.GetEnum<EpochState>(1),
        reader.GetInstant(2),
        reader.GetNullableInstant(3),
        reader.GetInt32(4),
        reader.GetString(5),
        reader.GetSeq(6),
        reader.GetNullableSeq(7));
}
