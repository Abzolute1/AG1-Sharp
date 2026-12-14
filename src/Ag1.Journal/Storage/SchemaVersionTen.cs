namespace Ag1.Journal.Storage;

/// <summary>
/// Journal schema version 10 (P8.4 contract 5; plan revision 124, design notes H3): the <c>approvals</c>
/// table rebuilt with the subject <c>host.uninstall</c>, its rows copied unchanged. Kept apart from <see cref="JournalSchema"/>
/// for length; that type applies it after version 9.
/// </summary>
internal static class SchemaVersionTen
{
    /// <summary>The migration from version 9.</summary>
    public const string Script = """
        CREATE TABLE approvals_v10 (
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
                    'mcp.register', 'mcp.tool', 'host.uninstall')),
            stream_id TEXT,
            CHECK ((subject = 'operation') = (op_id IS NOT NULL)),
            CHECK ((subject = 'operation') = (stream_id IS NULL))
        ) WITHOUT ROWID;

        INSERT INTO approvals_v10 (
            approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc,
            request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq, subject, stream_id)
        SELECT
            approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc,
            request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq, subject, stream_id
        FROM approvals;

        DROP TABLE approvals;
        ALTER TABLE approvals_v10 RENAME TO approvals;
        CREATE INDEX approvals_by_operation ON approvals (op_id);
        """;
}
