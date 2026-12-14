using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>context_ledger</c> projection. There is no update: an entry is never rewritten (CV-6).</summary>
internal sealed class LedgerTable : IDisposable
{
    private const string Columns = "session_id, message_seq, reduced_seq, rung, stub_digest, artifact_id";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _rung;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _listAll;
    private readonly SqliteCommand _listSession;

    public LedgerTable(JournalDatabase database)
    {
        _database = database;
        _rung = new SqliteCommand(
            "SELECT MAX(rung) FROM context_ledger WHERE session_id = $session AND message_seq = $message AND reduced_seq > $after;",
            database.Connection).Declare("$session", "$message", "$after");
        _insert = new SqliteCommand(
            "INSERT INTO context_ledger (" + Columns + ") VALUES ($session, $message, $reduced, $rung, $stub, $artifact);",
            database.Connection).Declare("$session", "$message", "$reduced", "$rung", "$stub", "$artifact");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM context_ledger ORDER BY session_id, message_seq, reduced_seq;", database.Connection);
        _listSession = new SqliteCommand(
            "SELECT " + Columns + " FROM context_ledger WHERE session_id = $session ORDER BY reduced_seq, message_seq;",
            database.Connection).Declare("$session");
    }

    /// <summary>The rung a message stands at, counting only entries after <paramref name="ledgerStart"/>.</summary>
    public Rung CurrentRung(SessionId session, long messageSeq, Seq ledgerStart) =>
        _database.Use(_rung).Bind("$session", session).Bind("$message", messageSeq).Bind("$after", ledgerStart.Value).ExecuteScalar() is long rung
            ? (Rung)rung
            : Rung.Verbatim;

    public void Insert(LedgerRow row) =>
        _database.Use(_insert)
            .Bind("$session", row.SessionId)
            .Bind("$message", row.MessageSeq)
            .Bind("$reduced", row.ReducedSeq.Value)
            .Bind("$rung", (int)row.Rung)
            .Bind("$stub", row.StubDigest)
            .Bind("$artifact", row.ArtifactId is { } artifact ? TypedId.Format(artifact) : null)
            .ExecuteNonQuery();

    public List<LedgerRow> ListAll() => ReadAll(_database.Use(_listAll));

    /// <summary>Every entry of one session, in the order they were recorded.</summary>
    public List<LedgerRow> ListSession(SessionId session) => ReadAll(_database.Use(_listSession).Bind("$session", session));

    public void Dispose()
    {
        _rung.Dispose();
        _insert.Dispose();
        _listAll.Dispose();
        _listSession.Dispose();
    }

    private static List<LedgerRow> ReadAll(SqliteCommand command)
    {
        var rows = new List<LedgerRow>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new LedgerRow(
                reader.GetId<SessionId>(0),
                reader.GetInt64(1),
                reader.GetSeq(2),
                (Rung)reader.GetInt32(3),
                reader.GetNullableDigest(4),
                reader.IsDBNull(5) ? null : reader.GetId<ArtifactId>(5)));
        }

        return rows;
    }
}
