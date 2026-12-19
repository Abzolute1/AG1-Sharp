using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>verification_receipts</c> projection.</summary>
internal sealed class ReceiptTable : IDisposable
{
    private const string Columns =
        "receipt_id, session_id, goal_id, op_id, verifier_id, kind, verifier_config_digest, argv_digest, exit_code, status, "
        + "source_revision_before, source_revision_after, output_artifact_id, baseline, recorded_seq, results, strength, review";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _listSession;
    private readonly SqliteCommand _listGoal;
    private readonly SqliteCommand _latestId;
    private readonly SqliteCommand _listAll;

    public ReceiptTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM verification_receipts WHERE receipt_id = $id;", database.Connection).Declare("$id");
        _insert = new SqliteCommand(
            "INSERT INTO verification_receipts (" + Columns + ") VALUES ($id, $session, $goal, $op, $verifier, $kind, $config, $argv, $exit, $status, $before, $after, $output, $baseline, $seq, $results, $strength, $review);",
            database.Connection).Declare("$id", "$session", "$goal", "$op", "$verifier", "$kind", "$config", "$argv", "$exit", "$status", "$before", "$after", "$output", "$baseline", "$seq", "$results", "$strength", "$review");
        _listSession = new SqliteCommand("SELECT " + Columns + " FROM verification_receipts WHERE session_id = $session ORDER BY recorded_seq;", database.Connection).Declare("$session");
        _listGoal = new SqliteCommand("SELECT " + Columns + " FROM verification_receipts WHERE goal_id = $goal ORDER BY recorded_seq;", database.Connection).Declare("$goal");
        _latestId = new SqliteCommand(
            "SELECT receipt_id FROM verification_receipts WHERE goal_id = $goal AND verifier_id = $verifier ORDER BY recorded_seq DESC LIMIT 1;",
            database.Connection).Declare("$goal", "$verifier");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM verification_receipts ORDER BY receipt_id;", database.Connection);
    }

    public ReceiptRow? Find(VerificationId receiptId)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", receiptId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Insert(ReceiptRow row) =>
        _database.Use(_insert)
            .Bind("$id", row.ReceiptId)
            .Bind("$session", row.SessionId)
            .Bind("$goal", row.GoalId is { } goal ? TypedId.Format(goal) : null)
            .Bind("$op", row.OperationId)
            .Bind("$verifier", row.VerifierId)
            .Bind("$kind", row.Kind.ToString())
            .Bind("$config", row.VerifierConfigDigest)
            .Bind("$argv", row.ArgvDigest)
            .Bind("$exit", row.ExitCode)
            .Bind("$status", row.Status.ToString())
            .Bind("$before", row.SourceRevisionBefore)
            .Bind("$after", row.SourceRevisionAfter)
            .Bind("$output", row.OutputArtifact)
            .Bind("$baseline", row.Baseline ? 1 : 0)
            .Bind("$seq", row.RecordedSeq.Value)
            .Bind("$results", row.Results is { } results ? ReceiptResults.ToText(results) : null)
            .Bind("$strength", row.Strength is { } strength ? ReceiptStrength.ToText(strength) : null)
            .Bind("$review", row.Review is { } review ? ReceiptReview.ToText(review) : null)
            .ExecuteNonQuery();

    public List<ReceiptRow> ListSession(SessionId sessionId) => Read(_database.Use(_listSession).Bind("$session", sessionId));

    /// <summary>The receipts recorded under <paramref name="goalId"/>, oldest first.</summary>
    public List<ReceiptRow> ListGoal(GoalId goalId) => Read(_database.Use(_listGoal).Bind("$goal", goalId));

    /// <summary>The latest receipt id for one verifier in this goal, without loading earlier runs or their results.</summary>
    public VerificationId? LatestId(GoalId goalId, string verifierId)
    {
        using SqliteDataReader reader = _database.Use(_latestId).Bind("$goal", goalId).Bind("$verifier", verifierId).ExecuteReader();
        return reader.Read() ? reader.GetId<VerificationId>(0) : null;
    }

    public List<ReceiptRow> ListAll() => Read(_database.Use(_listAll));

    public void Dispose()
    {
        _find.Dispose();
        _insert.Dispose();
        _listSession.Dispose();
        _listGoal.Dispose();
        _latestId.Dispose();
        _listAll.Dispose();
    }

    private static List<ReceiptRow> Read(SqliteCommand command)
    {
        var rows = new List<ReceiptRow>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static ReceiptRow Map(SqliteDataReader reader) => new(
        reader.GetId<VerificationId>(0),
        reader.GetId<SessionId>(1),
        reader.IsDBNull(2) ? null : reader.GetId<GoalId>(2),
        reader.GetId<OperationId>(3),
        reader.GetString(4),
        reader.GetEnum<VerifierKind>(5),
        reader.GetDigest(6),
        reader.GetDigest(7),
        reader.GetInt32(8),
        reader.GetEnum<VerificationStatus>(9),
        reader.GetDigest(10),
        reader.GetDigest(11),
        reader.GetId<ArtifactId>(12),
        reader.GetInt32(13) != 0,
        reader.GetSeq(14),
        reader.IsDBNull(15) ? null : ReceiptResults.FromText(reader.GetString(15)),
        reader.IsDBNull(16) ? null : ReceiptStrength.FromText(reader.GetString(16)),
        reader.IsDBNull(17) ? null : ReceiptReview.FromText(reader.GetString(17)));
}
