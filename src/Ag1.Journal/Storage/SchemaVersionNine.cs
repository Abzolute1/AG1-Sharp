namespace Ag1.Journal.Storage;

/// <summary>
/// Journal schema version 9 (P7.4 contract 10; plan revision 109, design notes C8): the <c>mcp_servers</c> and
/// <c>mcp_tools</c> projections, and the <c>approvals</c> table rebuilt with the two MCP subjects (<c>mcp.register</c>,
/// <c>mcp.tool</c>), its rows copied unchanged. Kept apart from <see cref="JournalSchema"/> for length; that type applies it
/// after version 8.
/// </summary>
internal static class SchemaVersionNine
{
    /// <summary>The migration from version 8.</summary>
    public const string Script = """
        CREATE TABLE mcp_servers (
            name TEXT PRIMARY KEY CHECK (length(name) BETWEEN 1 AND 32),
            transport TEXT NOT NULL CHECK (transport IN ('stdio', 'http')),
            definition TEXT NOT NULL,
            identity_digest BLOB NOT NULL CHECK (length(identity_digest) = 32),
            state TEXT NOT NULL CHECK (state IN ('enabled', 'disabled')),
            changed_seq INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE TABLE mcp_tools (
            server TEXT NOT NULL REFERENCES mcp_servers (name),
            tool TEXT NOT NULL CHECK (length(tool) BETWEEN 1 AND 128),
            metadata_digest BLOB NOT NULL CHECK (length(metadata_digest) = 32),
            permission TEXT NOT NULL CHECK (permission IN ('ask', 'allow', 'deny')),
            effect TEXT NOT NULL CHECK (effect IN ('read', 'write', 'unknown', 'consequential')),
            state TEXT NOT NULL CHECK (state IN ('approved', 'drifted')),
            changed_seq INTEGER NOT NULL,
            PRIMARY KEY (server, tool)
        ) WITHOUT ROWID;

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
        """;
}
