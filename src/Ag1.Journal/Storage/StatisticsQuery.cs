using System.Globalization;
using Ag1.Domain.Primitives;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Counts the rows of every journal table in one consistent read.</summary>
internal static class StatisticsQuery
{
    public static JournalStatistics Read(JournalDatabase database)
    {
        (Seq headSeq, _, Epoch epoch) = database.ReadHead();
        using var events = new SqliteCommand("SELECT count(*) FROM events;", database.Connection);
        using var epochs = new SqliteCommand("SELECT count(*) FROM epochs;", database.Connection);
        using var sessions = new SqliteCommand("SELECT count(*) FROM sessions;", database.Connection);
        using var operations = new SqliteCommand("SELECT count(*) FROM operations;", database.Connection);
        using var approvals = new SqliteCommand("SELECT count(*) FROM approvals;", database.Connection);
        using var tickets = new SqliteCommand("SELECT count(*) FROM tickets;", database.Connection);
        using var blobs = new SqliteCommand("SELECT count(*) FROM blobs;", database.Connection);
        using var blobBytes = new SqliteCommand("SELECT coalesce(sum(size), 0) FROM blobs;", database.Connection);
        using var workspaceGrants = new SqliteCommand("SELECT count(*) FROM workspace_grants;", database.Connection);
        using var toolchainGrants = new SqliteCommand("SELECT count(*) FROM toolchain_grants;", database.Connection);
        using var turns = new SqliteCommand("SELECT count(*) FROM turns;", database.Connection);
        using var policyRules = new SqliteCommand("SELECT count(*) FROM policy_rules;", database.Connection);
        using var artifacts = new SqliteCommand("SELECT count(*) FROM artifacts;", database.Connection);
        using var ledger = new SqliteCommand("SELECT count(*) FROM context_ledger;", database.Connection);
        using var egress = new SqliteCommand("SELECT count(*) FROM egress_requests;", database.Connection);
        using var policyEgress = new SqliteCommand("SELECT count(*) FROM policy_egress;", database.Connection);
        return new JournalStatistics(
            headSeq,
            epoch,
            Scalar(database, events),
            Scalar(database, epochs),
            Scalar(database, sessions),
            Scalar(database, operations),
            Scalar(database, approvals),
            Scalar(database, tickets),
            Scalar(database, blobs),
            Scalar(database, blobBytes),
            Scalar(database, workspaceGrants),
            Scalar(database, toolchainGrants),
            OperationsByState(database))
        {
            Turns = Scalar(database, turns),
            PolicyRules = Scalar(database, policyRules),
            Artifacts = Scalar(database, artifacts),
            LedgerEntries = Scalar(database, ledger),
            EgressRequests = Scalar(database, egress),
            PolicyEgressEntries = Scalar(database, policyEgress),
        };
    }

    private static long Scalar(JournalDatabase database, SqliteCommand command) =>
        Convert.ToInt64(database.Use(command).ExecuteScalar(), CultureInfo.InvariantCulture);

    private static SortedDictionary<string, long> OperationsByState(JournalDatabase database)
    {
        var byState = new SortedDictionary<string, long>(StringComparer.Ordinal);
        using var command = new SqliteCommand("SELECT state, count(*) FROM operations GROUP BY state;", database.Connection);
        using SqliteDataReader reader = database.Use(command).ExecuteReader();
        while (reader.Read())
        {
            byState[reader.GetString(0)] = reader.GetInt64(1);
        }

        return byState;
    }
}
