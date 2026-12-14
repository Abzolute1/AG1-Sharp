using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Tests.Support;

/// <summary>The SQL of <see cref="Tamper"/> for journal schema 9 (plan revision 109, design notes C8), kept apart for its length.</summary>
internal static class SchemaNineSql
{
    /// <summary>Makes the file exactly what a schema version 8 build wrote: no MCP tables and the approvals of version 8 (plan revision 109, mcp-P7.md C8), version 8.</summary>
    public static void DowngradeToVersionEight(SqliteConnection connection)
    {
        using var command = new SqliteCommand(
            """
            DROP TABLE mcp_tools; DROP TABLE mcp_servers;
            CREATE TABLE approvals_v8 (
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
                        'goal.review', 'goal.resume', 'budget.resolve', 'verifier.activate', 'undo', 'secret.set', 'secret.delete')),
                stream_id TEXT,
                CHECK ((subject = 'operation') = (op_id IS NOT NULL)),
                CHECK ((subject = 'operation') = (stream_id IS NULL))
            ) WITHOUT ROWID;

            INSERT INTO approvals_v8 (
                approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc,
                request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq, subject, stream_id)
            SELECT
                approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc,
                request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq, subject, stream_id
            FROM approvals;

            DROP TABLE approvals;
            ALTER TABLE approvals_v8 RENAME TO approvals;
            CREATE INDEX approvals_by_operation ON approvals (op_id);
            PRAGMA user_version = 8; UPDATE meta SET value = '8' WHERE key = 'schema_version';
            """,
            connection);
        command.ExecuteNonQuery();
    }

    /// <summary>Sets every MCP tool's permission.</summary>
    public static void SetToolPermission(SqliteConnection connection, string permission)
    {
        using var command = new SqliteCommand("UPDATE mcp_tools SET permission = $value;", connection);
        command.Parameters.AddWithValue("$value", permission);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    /// <summary>Sets every MCP server's state.</summary>
    public static void SetServerState(SqliteConnection connection, string state)
    {
        using var command = new SqliteCommand("UPDATE mcp_servers SET state = $value;", connection);
        command.Parameters.AddWithValue("$value", state);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    /// <summary>Makes the file exactly what a schema version 9 build wrote: the approvals without <c>host.uninstall</c> (plan revision 124, H3).</summary>
    public static void DowngradeToVersionNine(SqliteConnection connection)
    {
        using var command = new SqliteCommand(
            """
            CREATE TABLE approvals_v9 (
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
                        'goal.review', 'goal.resume', 'budget.resolve', 'verifier.activate', 'undo', 'secret.set', 'secret.delete',
                        'mcp.register', 'mcp.tool')),
                stream_id TEXT,
                CHECK ((subject = 'operation') = (op_id IS NOT NULL)),
                CHECK ((subject = 'operation') = (stream_id IS NULL))
            ) WITHOUT ROWID;

            INSERT INTO approvals_v9 (
                approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc,
                request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq, subject, stream_id)
            SELECT
                approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc,
                request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq, subject, stream_id
            FROM approvals;

            DROP TABLE approvals;
            ALTER TABLE approvals_v9 RENAME TO approvals;
            CREATE INDEX approvals_by_operation ON approvals (op_id);
            PRAGMA user_version = 9; UPDATE meta SET value = '9' WHERE key = 'schema_version';
            """,
            connection);
        command.ExecuteNonQuery();
    }
}
