namespace Ag1.Journal.Storage;

/// <summary>
/// Journal schema version 15 (2026-12-10, the rigorous goal): a verification receipt may be of the kind <c>Strength</c>, a check that the
/// goal's tests notice changes of the sources they test, and it carries what it measured; or of the kind <c>Review</c>, an independent
/// review of the goal's work, and it carries what the review came to. The <c>verification_receipts</c> table admits only <c>Build</c> and
/// <c>Test</c> since version 6, and SQLite does not widen a check in place, so the table is rebuilt with the two kinds and two columns:
/// <c>strength</c>, the measured results as canonical JSON, present exactly on a strength receipt, and <c>review</c>, the review's counts
/// and reason as canonical JSON, present exactly on a review receipt. Every row is copied unchanged and its indexes made again. The review
/// was added to this version before any data directory was migrated to it (nothing of version 15 was packaged or activated), so one
/// version carries both kinds. No other table names a receipt, so nothing refers to the rows it moves. The version also makes a build that
/// knows no strength receipt refuse the journal by its version instead of failing on an event. Kept apart from <see cref="JournalSchema"/> for
/// length; that type applies it after version 14.
/// </summary>
internal static class SchemaVersionFifteen
{
    /// <summary>The migration from version 14.</summary>
    public const string Script = """
        CREATE TABLE verification_receipts_v15 (
            receipt_id TEXT PRIMARY KEY,
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            goal_id TEXT REFERENCES goals (goal_id),
            op_id TEXT NOT NULL REFERENCES operations (op_id),
            verifier_id TEXT NOT NULL,
            kind TEXT NOT NULL CHECK (kind IN ('Build', 'Test', 'Strength', 'Review')),
            verifier_config_digest BLOB NOT NULL CHECK (length(verifier_config_digest) = 32),
            argv_digest BLOB NOT NULL CHECK (length(argv_digest) = 32),
            exit_code INTEGER NOT NULL,
            status TEXT NOT NULL CHECK (status IN ('Passed', 'Failed', 'NoTests', 'TimedOut', 'Inconclusive')),
            source_revision_before BLOB NOT NULL CHECK (length(source_revision_before) = 32),
            source_revision_after BLOB NOT NULL CHECK (length(source_revision_after) = 32),
            output_artifact_id TEXT NOT NULL REFERENCES artifacts (artifact_id),
            baseline INTEGER NOT NULL CHECK (baseline IN (0, 1)),
            recorded_seq INTEGER NOT NULL,
            results TEXT CHECK (results IS NULL OR (status = 'Failed' AND kind = 'Test')),
            strength TEXT,
            review TEXT,
            CHECK ((kind = 'Strength') = (strength IS NOT NULL)),
            CHECK ((kind = 'Review') = (review IS NOT NULL))
        ) WITHOUT ROWID;

        INSERT INTO verification_receipts_v15 (
            receipt_id, session_id, goal_id, op_id, verifier_id, kind, verifier_config_digest, argv_digest, exit_code, status,
            source_revision_before, source_revision_after, output_artifact_id, baseline, recorded_seq, results, strength, review)
        SELECT
            receipt_id, session_id, goal_id, op_id, verifier_id, kind, verifier_config_digest, argv_digest, exit_code, status,
            source_revision_before, source_revision_after, output_artifact_id, baseline, recorded_seq, results, NULL, NULL
        FROM verification_receipts;

        DROP TABLE verification_receipts;
        ALTER TABLE verification_receipts_v15 RENAME TO verification_receipts;
        CREATE INDEX verification_receipts_by_goal ON verification_receipts (goal_id);
        CREATE INDEX verification_receipts_by_session ON verification_receipts (session_id);
        """;
}
