using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Tests.Support;

/// <summary>The SQL of <see cref="Tamper"/> for journal schema 15 (2026-12-10, the strength receipt), kept apart for its length.</summary>
internal static class SchemaFifteenSql
{
    /// <summary>
    /// Gives <c>verification_receipts</c> back the table a version 14 build wrote: the definition of version 6 and the <c>results</c> column of
    /// version 7, without the kinds <c>Strength</c> and <c>Review</c> and their columns. A strength or review receipt in the file makes the copy fail,
    /// as it must.
    /// </summary>
    public static void DropStrength(SqliteConnection connection)
    {
        using var command = new SqliteCommand(
            """
            ALTER TABLE verification_receipts RENAME TO verification_receipts_v15;
            CREATE TABLE verification_receipts (
                receipt_id TEXT PRIMARY KEY,
                session_id TEXT NOT NULL REFERENCES sessions (session_id),
                goal_id TEXT REFERENCES goals (goal_id),
                op_id TEXT NOT NULL REFERENCES operations (op_id),
                verifier_id TEXT NOT NULL,
                kind TEXT NOT NULL CHECK (kind IN ('Build', 'Test')),
                verifier_config_digest BLOB NOT NULL CHECK (length(verifier_config_digest) = 32),
                argv_digest BLOB NOT NULL CHECK (length(argv_digest) = 32),
                exit_code INTEGER NOT NULL,
                status TEXT NOT NULL CHECK (status IN ('Passed', 'Failed', 'NoTests', 'TimedOut', 'Inconclusive')),
                source_revision_before BLOB NOT NULL CHECK (length(source_revision_before) = 32),
                source_revision_after BLOB NOT NULL CHECK (length(source_revision_after) = 32),
                output_artifact_id TEXT NOT NULL REFERENCES artifacts (artifact_id),
                baseline INTEGER NOT NULL CHECK (baseline IN (0, 1)),
                recorded_seq INTEGER NOT NULL
            ) WITHOUT ROWID;
            ALTER TABLE verification_receipts ADD COLUMN results TEXT
                CHECK (results IS NULL OR (status = 'Failed' AND kind = 'Test'));
            INSERT INTO verification_receipts
            SELECT receipt_id, session_id, goal_id, op_id, verifier_id, kind, verifier_config_digest, argv_digest, exit_code, status,
                source_revision_before, source_revision_after, output_artifact_id, baseline, recorded_seq, results
            FROM verification_receipts_v15;
            DROP TABLE verification_receipts_v15;
            CREATE INDEX verification_receipts_by_goal ON verification_receipts (goal_id);
            CREATE INDEX verification_receipts_by_session ON verification_receipts (session_id);
            """,
            connection);
        command.ExecuteNonQuery();
    }
}
