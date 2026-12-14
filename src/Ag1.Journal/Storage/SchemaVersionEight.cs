namespace Ag1.Journal.Storage;

/// <summary>
/// Journal schema version 8 (plan revisions 90 and 91, design notes C35): the vault's <c>secrets</c>
/// table, the <c>approvals</c> table rebuilt with the two vault subjects (<c>secret.set</c>, <c>secret.delete</c>, SI-11),
/// its rows copied unchanged, and the policy's <c>hello_required</c>, which C36's Windows Hello setting uses, so that P6
/// has one schema version. Kept apart from <see cref="JournalSchema"/> for length; that type applies it after version 7.
/// </summary>
internal static class SchemaVersionEight
{
    /// <summary>The migration from version 7.</summary>
    public const string Script = """
        CREATE TABLE secrets (
            kind TEXT NOT NULL CHECK (length(kind) BETWEEN 1 AND 64),
            name TEXT NOT NULL CHECK (length(name) BETWEEN 1 AND 128),
            ciphertext BLOB NOT NULL,
            updated_utc TEXT NOT NULL,
            PRIMARY KEY (kind, name)
        ) WITHOUT ROWID;

        ALTER TABLE policy ADD COLUMN hello_required INTEGER NOT NULL DEFAULT 0 CHECK (hello_required IN (0, 1));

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
        """;
}
