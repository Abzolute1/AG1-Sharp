using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>
/// The journal schema as numbered, forward-only migrations. Version 1 is exactly the eight tables of
/// design spec §7.3.1; version 2 adds the grant tables of P2.4 contract 8; version 3 adds the turn and policy
/// tables of P3.4 contract 11 and the taint flag of a session; version 4 adds the tables of P4.4 contract 19 and
/// what a session knows about its context ledger, and the two tables of Host-mediated egress (§7.3.4, plan
/// revision 8); version 5 holds the host-control approvals and a session's own mode (P3.5 batch 3, plan revisions
/// 23 and 25); version 6 adds the fourteen remaining tables of P4.4 contract 19, what a session and an operation
/// know of them, and five host-control subjects (plan revision 35, design notes); version 7 adds
/// a receipt's certified test results (plan revision 60, design notes B5); version 8 adds the vault's
/// <c>secrets</c> table (plan revision 90, design notes C35) and the policy's
/// <c>hello_required</c>, which C36's Windows Hello setting uses, so that P6 has one schema version (revision 91). A migration
/// only adds: tables, or a column with a default; no row an earlier version wrote is rewritten. Versions 5, 6 and 8
/// rebuild the <c>approvals</c> table, since SQLite cannot make <c>op_id</c> optional or widen a check in place, and
/// copy every row unchanged. Version 11 adds the cost meter's <c>usage_days</c>; version 12 a session's <c>access</c> level, Standard or Full access (2026-12-03).
/// Version 13 (the owner, 2026-12-05, row D-P8-115) changes no table: it admits <c>goal.paused</c> and the new limits a
/// <c>goal.resumed</c> may carry, so that a build that knows neither refuses the journal by its version instead of failing on an event.
/// A paused goal is <c>Stalled</c> with no <c>stall_reason</c>, which version 6's check already admits, and a resume writes the goal's
/// limits into its existing columns; its migration is the stamp alone. Version 14 (row D-P8-124) adds a subagent's
/// <c>limit_turns_none</c>, for a child that runs without a limit of turns. Version 15 (2026-12-10) rebuilds <c>verification_receipts</c>
/// with two more kinds, <c>Strength</c> and <c>Review</c>, their results in <c>strength</c> and <c>review</c>, every row copied unchanged.
/// Version 16 (2026-12-10, plan first) adds the plan's tables of <see cref="SchemaVersionSixteen"/>: the goals whose plans are accepted by
/// rule, and the revisions of accepted plans.
/// Version 17 (skills of 2026-12-10, <see cref="SchemaVersionSeventeen"/>) changes no table: it admits the skills' events; its migration
/// is the stamp alone. Version 18 (owner memory of 2026-12-12, <see cref="SchemaVersionEighteen"/>) changes no table either: it admits the
/// owner's own memory writes; its migration is the stamp alone.
/// Version 19 admits a source on <c>turn.model_usage</c>. Existing events and tables are unchanged.
/// Version 20 adds the session.image_created event. Existing rows need no rewrite.
/// Stamp the journal so older readers reject it by version before decoding the new records.
/// </summary>
internal static class JournalSchema
{
    /// <summary>The schema version this build creates and the highest it opens.</summary>
    public const int Version = 20;

    /// <summary>Stamps <see cref="Version"/>; spelled out beside it, because a pragma takes no parameter.</summary>
    public const string UserVersionPragma = "PRAGMA user_version = 20;";

    /// <summary>The SQLite <c>application_id</c> of a journal: the bytes "AG1S".</summary>
    public const int ApplicationId = 0x41473153;

    private const string Version1 = """
        CREATE TABLE meta (
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        ) WITHOUT ROWID;

        CREATE TABLE epochs (
            epoch INTEGER PRIMARY KEY,
            state TEXT NOT NULL CHECK (state IN ('Open', 'Closed', 'Fenced')),
            opened_utc TEXT NOT NULL,
            closed_utc TEXT,
            host_pid INTEGER NOT NULL,
            host_version TEXT NOT NULL,
            first_seq INTEGER NOT NULL,
            last_seq INTEGER
        );

        CREATE TABLE events (
            seq INTEGER PRIMARY KEY,
            event_id TEXT NOT NULL UNIQUE,
            epoch INTEGER NOT NULL,
            stream_id TEXT NOT NULL,
            stream_seq INTEGER NOT NULL,
            type TEXT NOT NULL,
            schema_ver INTEGER NOT NULL,
            occurred_utc TEXT NOT NULL,
            causation_id TEXT,
            correlation_id TEXT,
            payload BLOB NOT NULL,
            payload_sha256 BLOB NOT NULL CHECK (length(payload_sha256) = 32),
            prev_hash BLOB NOT NULL CHECK (length(prev_hash) = 32),
            hash BLOB NOT NULL CHECK (length(hash) = 32),
            UNIQUE (stream_id, stream_seq)
        );

        CREATE TABLE sessions (
            session_id TEXT PRIMARY KEY,
            workspace_id TEXT NOT NULL,
            state TEXT NOT NULL,
            workspace_mutation_seq INTEGER NOT NULL,
            policy_revision BLOB NOT NULL CHECK (length(policy_revision) = 32),
            epoch_last_active INTEGER NOT NULL,
            created_seq INTEGER NOT NULL,
            last_seq INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE TABLE operations (
            op_id TEXT PRIMARY KEY,
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            kind TEXT NOT NULL,
            idempotency_key BLOB NOT NULL UNIQUE CHECK (length(idempotency_key) = 32),
            state TEXT NOT NULL,
            effect TEXT NOT NULL,
            action_digest BLOB NOT NULL CHECK (length(action_digest) = 32),
            result_digest BLOB CHECK (result_digest IS NULL OR length(result_digest) = 32),
            epoch_created INTEGER NOT NULL,
            epoch_started INTEGER,
            proposed_seq INTEGER NOT NULL,
            last_seq INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE TABLE approvals (
            approval_id TEXT PRIMARY KEY,
            op_id TEXT NOT NULL REFERENCES operations (op_id),
            state TEXT NOT NULL,
            action_digest BLOB NOT NULL CHECK (length(action_digest) = 32),
            workspace_mutation_seq INTEGER NOT NULL,
            policy_revision BLOB NOT NULL CHECK (length(policy_revision) = 32),
            requested_utc TEXT NOT NULL,
            request_expires_utc TEXT NOT NULL,
            granted_utc TEXT,
            grant_expires_utc TEXT,
            epoch INTEGER NOT NULL,
            last_seq INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE TABLE tickets (
            ticket_id TEXT PRIMARY KEY,
            op_id TEXT NOT NULL REFERENCES operations (op_id),
            epoch INTEGER NOT NULL,
            action_digest BLOB NOT NULL CHECK (length(action_digest) = 32),
            issued_utc TEXT NOT NULL,
            expires_utc TEXT NOT NULL,
            consumed_seq INTEGER,
            voided_seq INTEGER
        ) WITHOUT ROWID;

        CREATE TABLE blobs (
            sha256 BLOB PRIMARY KEY CHECK (length(sha256) = 32),
            size INTEGER NOT NULL,
            stored_utc TEXT NOT NULL
        ) WITHOUT ROWID;

        CREATE INDEX operations_by_session ON operations (session_id);
        CREATE INDEX approvals_by_operation ON approvals (op_id);
        CREATE INDEX tickets_by_operation ON tickets (op_id);
        """;

    private const string Version2 = """
        CREATE TABLE workspace_grants (
            workspace_id TEXT PRIMARY KEY,
            root_path TEXT NOT NULL,
            volume_serial TEXT NOT NULL,
            file_id TEXT NOT NULL,
            read_sid TEXT NOT NULL,
            write_sid TEXT NOT NULL,
            profile_name TEXT NOT NULL,
            pre_grant_sddl TEXT NOT NULL,
            state TEXT NOT NULL CHECK (state IN ('Active', 'Revoked')),
            granted_seq INTEGER NOT NULL,
            revoked_seq INTEGER
        ) WITHOUT ROWID;

        CREATE TABLE toolchain_grants (
            path TEXT PRIMARY KEY,
            workspace_id TEXT NOT NULL,
            capability_sid TEXT NOT NULL,
            pre_grant_sddl TEXT NOT NULL,
            state TEXT NOT NULL CHECK (state IN ('Active', 'Revoked')),
            granted_seq INTEGER NOT NULL,
            revoked_seq INTEGER
        ) WITHOUT ROWID;
        """;

    /// <summary>Creates every table of the current version in an empty database. The caller owns the transaction.</summary>
    private const string Version3 = """
        ALTER TABLE sessions ADD COLUMN tainted INTEGER NOT NULL DEFAULT 0;

        CREATE TABLE turns (
            turn_id TEXT PRIMARY KEY,
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            state TEXT NOT NULL CHECK (state IN ('Open', 'Ended')),
            outcome TEXT,
            requests INTEGER NOT NULL,
            pending_request INTEGER,
            pending_digest BLOB CHECK (pending_digest IS NULL OR length(pending_digest) = 32),
            pending_sent INTEGER NOT NULL,
            started_seq INTEGER NOT NULL,
            ended_seq INTEGER
        ) WITHOUT ROWID;

        CREATE INDEX turns_by_session ON turns (session_id);

        CREATE TABLE policy (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            mode TEXT NOT NULL,
            revision BLOB NOT NULL CHECK (length(revision) = 32),
            last_seq INTEGER NOT NULL
        );

        CREATE TABLE policy_rules (
            rule_key TEXT PRIMARY KEY,
            added_seq INTEGER NOT NULL
        ) WITHOUT ROWID;
        """;

    private const string Version4 = """
        ALTER TABLE sessions ADD COLUMN context_key BLOB CHECK (context_key IS NULL OR length(context_key) = 32);
        ALTER TABLE sessions ADD COLUMN ledger_seq INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE sessions ADD COLUMN context_messages INTEGER NOT NULL DEFAULT 0;

        CREATE TABLE artifacts (
            artifact_id TEXT PRIMARY KEY,
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            kind TEXT NOT NULL CHECK (kind IN ('Result', 'Payload', 'Output')),
            sha256 BLOB NOT NULL CHECK (length(sha256) = 32),
            bytes INTEGER NOT NULL,
            tool TEXT NOT NULL,
            op_id TEXT REFERENCES operations (op_id),
            turn_id TEXT REFERENCES turns (turn_id),
            selector TEXT,
            message_seq INTEGER,
            file_reference TEXT,
            lines TEXT,
            recorded_seq INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE INDEX artifacts_by_session ON artifacts (session_id);
        CREATE INDEX artifacts_by_operation ON artifacts (op_id);

        CREATE TABLE context_ledger (
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            message_seq INTEGER NOT NULL,
            reduced_seq INTEGER NOT NULL,
            rung INTEGER NOT NULL CHECK (rung BETWEEN 1 AND 7),
            stub_digest BLOB CHECK (stub_digest IS NULL OR length(stub_digest) = 32),
            artifact_id TEXT REFERENCES artifacts (artifact_id),
            PRIMARY KEY (session_id, message_seq, reduced_seq)
        ) WITHOUT ROWID;

        CREATE TABLE egress_requests (
            op_id TEXT NOT NULL REFERENCES operations (op_id),
            request_seq INTEGER NOT NULL,
            state TEXT NOT NULL CHECK (state IN ('Requested', 'Completed', 'Denied', 'Failed')),
            method TEXT NOT NULL,
            origin TEXT NOT NULL,
            url_sha256 BLOB NOT NULL CHECK (length(url_sha256) = 32),
            body_sha256 BLOB CHECK (body_sha256 IS NULL OR length(body_sha256) = 32),
            body_bytes INTEGER NOT NULL,
            remote_address TEXT,
            status INTEGER,
            response_sha256 BLOB CHECK (response_sha256 IS NULL OR length(response_sha256) = 32),
            response_bytes INTEGER,
            truncated INTEGER,
            reason TEXT,
            requested_seq INTEGER NOT NULL,
            closed_seq INTEGER,
            PRIMARY KEY (op_id, request_seq)
        ) WITHOUT ROWID;

        CREATE TABLE policy_egress (
            entry_key TEXT PRIMARY KEY,
            added_seq INTEGER NOT NULL
        ) WITHOUT ROWID;
        """;

    /// <summary>A receipt's certified test results, as canonical JSON; only a failed test run has them (B5).</summary>
    private const string Version7 = """
        ALTER TABLE verification_receipts ADD COLUMN results TEXT
            CHECK (results IS NULL OR (status = 'Failed' AND kind = 'Test'));
        """;

    private const string Version5 = """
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

        INSERT INTO approvals_v5 (
            approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc,
            request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq, subject, stream_id)
        SELECT
            approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc,
            request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq, 'operation', NULL
        FROM approvals;

        DROP TABLE approvals;
        ALTER TABLE approvals_v5 RENAME TO approvals;
        CREATE INDEX approvals_by_operation ON approvals (op_id);

        ALTER TABLE sessions ADD COLUMN mode TEXT CHECK (mode IS NULL OR mode IN ('ReadOnly', 'Interactive', 'Autonomous'));
        """;

    public static void CreateTables(SqliteConnection connection, SqliteTransaction? transaction) =>
        Migrate(connection, transaction, fromVersion: 0);

    /// <summary>Applies, in order, every migration after <paramref name="fromVersion"/>. The caller owns the transaction.</summary>
    public static void Migrate(SqliteConnection connection, SqliteTransaction? transaction, int fromVersion)
    {
        if (fromVersion < 1)
        {
            using var first = new SqliteCommand(Version1, connection, transaction);
            first.ExecuteNonQuery();
        }

        if (fromVersion < 2)
        {
            using var second = new SqliteCommand(Version2, connection, transaction);
            second.ExecuteNonQuery();
        }

        if (fromVersion < 3)
        {
            using var third = new SqliteCommand(Version3, connection, transaction);
            third.ExecuteNonQuery();
        }

        if (fromVersion < 4)
        {
            using var fourth = new SqliteCommand(Version4, connection, transaction);
            fourth.ExecuteNonQuery();
        }

        if (fromVersion < 5)
        {
            using var fifth = new SqliteCommand(Version5, connection, transaction);
            fifth.ExecuteNonQuery();
        }

        if (fromVersion < 6)
        {
            using var sixth = new SqliteCommand(SchemaVersionSix.Script, connection, transaction);
            sixth.ExecuteNonQuery();
        }

        if (fromVersion < 7)
        {
            using var seventh = new SqliteCommand(Version7, connection, transaction);
            seventh.ExecuteNonQuery();
        }

        if (fromVersion < 8)
        {
            using var eighth = new SqliteCommand(SchemaVersionEight.Script, connection, transaction);
            eighth.ExecuteNonQuery();
        }

        MigrateFromEight(connection, transaction, fromVersion);
    }

    /// <summary>The migrations after version 8, applied in order; kept apart from <see cref="Migrate"/> for length.</summary>
    private static void MigrateFromEight(SqliteConnection connection, SqliteTransaction? transaction, int fromVersion)
    {
        if (fromVersion < 9)
        {
            using var ninth = new SqliteCommand(SchemaVersionNine.Script, connection, transaction);
            ninth.ExecuteNonQuery();
        }

        if (fromVersion < 10)
        {
            using var tenth = new SqliteCommand(SchemaVersionTen.Script, connection, transaction);
            tenth.ExecuteNonQuery();
        }

        if (fromVersion < 11)
        {
            using var eleventh = new SqliteCommand(SchemaVersionEleven.Script, connection, transaction);
            eleventh.ExecuteNonQuery();
        }

        if (fromVersion < 12)
        {
            using var twelfth = new SqliteCommand(SchemaVersionTwelve.Script, connection, transaction);
            twelfth.ExecuteNonQuery();
        }

        MigrateLater(connection, transaction, fromVersion);
    }

    /// <summary>The migrations after version 12, apart for length.</summary>
    private static void MigrateLater(SqliteConnection connection, SqliteTransaction? transaction, int fromVersion)
    {
        if (fromVersion < 14)
        {
            using var fourteenth = new SqliteCommand(SchemaVersionFourteen.Script, connection, transaction);
            fourteenth.ExecuteNonQuery();
        }

        if (fromVersion < 15)
        {
            using var fifteenth = new SqliteCommand(SchemaVersionFifteen.Script, connection, transaction);
            fifteenth.ExecuteNonQuery();
        }

        if (fromVersion < 16)
        {
            using var sixteenth = new SqliteCommand(SchemaVersionSixteen.Script, connection, transaction);
            sixteenth.ExecuteNonQuery();
        }
    }
}
