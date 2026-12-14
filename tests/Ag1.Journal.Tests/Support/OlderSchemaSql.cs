using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Tests.Support;

/// <summary>The SQL of <see cref="Tamper"/> that takes a journal back to schema 7 and to schema 5, kept apart for its length.</summary>
internal static class OlderSchemaSql
{
    /// <summary>After the downgrade to version 8, makes the file exactly what a schema version 7 build wrote: no vault table, no Hello column and the approvals of version 6 (plan revisions 90 and 91, C35), version 7.</summary>
    public static void DowngradeToVersionSeven(SqliteConnection connection)
    {
        using var command = new SqliteCommand(
            """
            DROP TABLE secrets; ALTER TABLE policy DROP COLUMN hello_required;
            CREATE TABLE approvals_v7 (
                approval_id TEXT PRIMARY KEY,
                op_id TEXT REFERENCES operations (op_id),
                state TEXT NOT NULL,
                action_digest BLOB NOT NULL CHECK (length(action_digest) = 32),
                workspace_mutation_seq INTEGER NOT NULL,
                policy_revision BLOB NOT NULL CHECK (length(policy_revision) = 32),
                requested_utc TEXT NOT NULL,
                request_expires_utc TEXT NOT NULL,
                granted_utc TEXT,
                grant_expires_utc TEXT,
                epoch INTEGER NOT NULL,
                last_seq INTEGER NOT NULL,
                subject TEXT NOT NULL DEFAULT 'operation'
                    CHECK (subject IN ('operation', 'workspace.grant', 'workspace.revoke', 'policy.set', 'session.mode',
                        'goal.review', 'goal.resume', 'budget.resolve', 'verifier.activate', 'undo')),
                stream_id TEXT,
                CHECK ((subject = 'operation') = (op_id IS NOT NULL)),
                CHECK ((subject = 'operation') = (stream_id IS NULL))
            ) WITHOUT ROWID;

            INSERT INTO approvals_v7 (
                approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc,
                request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq, subject, stream_id)
            SELECT
                approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc,
                request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq, subject, stream_id
            FROM approvals;

            DROP TABLE approvals;
            ALTER TABLE approvals_v7 RENAME TO approvals;
            CREATE INDEX approvals_by_operation ON approvals (op_id);
            PRAGMA user_version = 7; UPDATE meta SET value = '7' WHERE key = 'schema_version';
            """,
            connection);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// After the downgrade to version 7, makes the file exactly what a schema version 5 build wrote: none of the tables or columns of version 6, and
    /// the <c>approvals</c> table of version 5 with every row whose subject version 5 knows, version 5.
    /// </summary>
    public static void DowngradeToVersionFive(SqliteConnection connection)
    {
        using var command = new SqliteCommand(
            """
            DROP TABLE guard_observations; DROP TABLE compactions; DROP TABLE budget_entries; DROP TABLE verification_receipts;
            DROP TABLE jobs; DROP TABLE subagent_checkpoints; DROP TABLE subagents; DROP TABLE leases; DROP TABLE episodes;
            DROP TABLE memory_docs; DROP TABLE todo_items; DROP TABLE task_entries; DROP TABLE plans; DROP TABLE goals;
            ALTER TABLE operations DROP COLUMN undo_outcome; ALTER TABLE operations DROP COLUMN goal_id;
            ALTER TABLE sessions DROP COLUMN focus_checkpoint_id; ALTER TABLE sessions DROP COLUMN focus_blocker_id;
            ALTER TABLE sessions DROP COLUMN focus_next_action; ALTER TABLE sessions DROP COLUMN focus_subgoal;
            ALTER TABLE sessions DROP COLUMN focus_phase; ALTER TABLE sessions DROP COLUMN focus_objective;
            ALTER TABLE sessions DROP COLUMN goal_id; ALTER TABLE sessions DROP COLUMN subagent_id;
            ALTER TABLE sessions DROP COLUMN parent_session_id;
            CREATE TABLE approvals_v5 (
                approval_id TEXT PRIMARY KEY,
                op_id TEXT REFERENCES operations (op_id),
                state TEXT NOT NULL,
                action_digest BLOB NOT NULL CHECK (length(action_digest) = 32),
                workspace_mutation_seq INTEGER NOT NULL,
                policy_revision BLOB NOT NULL CHECK (length(policy_revision) = 32),
                requested_utc TEXT NOT NULL,
                request_expires_utc TEXT NOT NULL,
                granted_utc TEXT,
                grant_expires_utc TEXT,
                epoch INTEGER NOT NULL,
                last_seq INTEGER NOT NULL,
                subject TEXT NOT NULL DEFAULT 'operation'
                    CHECK (subject IN ('operation', 'workspace.grant', 'workspace.revoke', 'policy.set', 'session.mode')),
                stream_id TEXT,
                CHECK ((subject = 'operation') = (op_id IS NOT NULL)),
                CHECK ((subject = 'operation') = (stream_id IS NULL))
            ) WITHOUT ROWID;
            INSERT INTO approvals_v5 SELECT * FROM approvals
                WHERE subject IN ('operation', 'workspace.grant', 'workspace.revoke', 'policy.set', 'session.mode');
            DROP TABLE approvals;
            ALTER TABLE approvals_v5 RENAME TO approvals;
            CREATE INDEX approvals_by_operation ON approvals (op_id);
            PRAGMA user_version = 5;
            UPDATE meta SET value = '5' WHERE key = 'schema_version';
            """,
            connection);
        command.ExecuteNonQuery();
    }
}
