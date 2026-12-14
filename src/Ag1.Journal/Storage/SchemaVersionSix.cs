namespace Ag1.Journal.Storage;

/// <summary>
/// Journal schema version 6 (design spec P4.4 contract 19, plan revision 35, design notes):
/// the fourteen tables of P4 that version 4 did not build, the columns a session and an operation gain for them,
/// and the <c>approvals</c> table rebuilt with five more host-control subjects, its rows copied unchanged. It is kept
/// apart from <see cref="JournalSchema"/> only for length; that type applies it, in order, after version 5.
/// </summary>
internal static class SchemaVersionSix
{
    /// <summary>The migration from version 5.</summary>
    public const string Script = """
        CREATE TABLE approvals_v6 (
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

        INSERT INTO approvals_v6 (
            approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc,
            request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq, subject, stream_id)
        SELECT
            approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc,
            request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq, subject, stream_id
        FROM approvals;

        DROP TABLE approvals;
        ALTER TABLE approvals_v6 RENAME TO approvals;
        CREATE INDEX approvals_by_operation ON approvals (op_id);

        ALTER TABLE sessions ADD COLUMN parent_session_id TEXT;
        ALTER TABLE sessions ADD COLUMN subagent_id TEXT;
        ALTER TABLE sessions ADD COLUMN goal_id TEXT;
        ALTER TABLE sessions ADD COLUMN focus_objective TEXT;
        ALTER TABLE sessions ADD COLUMN focus_phase TEXT;
        ALTER TABLE sessions ADD COLUMN focus_subgoal TEXT;
        ALTER TABLE sessions ADD COLUMN focus_next_action TEXT;
        ALTER TABLE sessions ADD COLUMN focus_blocker_id TEXT;
        ALTER TABLE sessions ADD COLUMN focus_checkpoint_id TEXT;
        ALTER TABLE operations ADD COLUMN goal_id TEXT;
        ALTER TABLE operations ADD COLUMN undo_outcome TEXT CHECK (undo_outcome IS NULL OR undo_outcome IN ('Completed', 'NotApplied'));

        CREATE TABLE goals (
            goal_id TEXT PRIMARY KEY,
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            phase TEXT NOT NULL CHECK (phase IN ('Planning', 'PlanSubmitted', 'Executing', 'Verifying', 'Committing',
                'Completed', 'ReviewRequired', 'Stalled', 'Abandoned')),
            mode TEXT NOT NULL CHECK (mode IN ('Direct', 'PlanFirst')),
            objective TEXT NOT NULL,
            criteria TEXT NOT NULL,
            allow_test_changes INTEGER NOT NULL CHECK (allow_test_changes IN (0, 1)),
            budget_tokens INTEGER NOT NULL CHECK (budget_tokens > 0),
            budget_wall_clock_ms INTEGER NOT NULL CHECK (budget_wall_clock_ms > 0),
            budget_tool_calls INTEGER NOT NULL CHECK (budget_tool_calls > 0),
            budget_model_requests INTEGER NOT NULL CHECK (budget_model_requests > 0),
            verifier_config_digest BLOB NOT NULL CHECK (length(verifier_config_digest) = 32),
            verifiers TEXT NOT NULL,
            baseline_manifest BLOB NOT NULL CHECK (length(baseline_manifest) = 32),
            source_revision BLOB NOT NULL CHECK (length(source_revision) = 32),
            started_utc TEXT NOT NULL,
            stall_reason TEXT CHECK (stall_reason IS NULL
                OR stall_reason IN ('NoProgress', 'Repetition', 'BudgetExhausted', 'UsageUnresolved')),
            stall_triple BLOB CHECK (stall_triple IS NULL OR length(stall_triple) = 32),
            stall_count INTEGER NOT NULL DEFAULT 0,
            guard_blocks INTEGER NOT NULL DEFAULT 0,
            started_seq INTEGER NOT NULL,
            outcome_seq INTEGER,
            last_seq INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE INDEX goals_by_session ON goals (session_id);

        CREATE TABLE plans (
            plan_id TEXT PRIMARY KEY,
            goal_id TEXT NOT NULL REFERENCES goals (goal_id),
            op_id TEXT NOT NULL REFERENCES operations (op_id),
            plan_digest BLOB NOT NULL CHECK (length(plan_digest) = 32),
            state TEXT NOT NULL CHECK (state IN ('Submitted', 'Accepted', 'Rejected')),
            reason TEXT,
            submitted_seq INTEGER NOT NULL,
            decided_seq INTEGER
        ) WITHOUT ROWID;

        CREATE INDEX plans_by_goal ON plans (goal_id);

        CREATE TABLE task_entries (
            entry_id TEXT PRIMARY KEY,
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            kind TEXT NOT NULL CHECK (kind IN ('Fact', 'Observation', 'Hypothesis', 'Decision', 'Constraint',
                'Assumption', 'Result', 'Failure')),
            statement TEXT NOT NULL,
            confidence TEXT CHECK (confidence IS NULL OR confidence IN ('Low', 'Medium', 'High')),
            reason TEXT,
            sources TEXT NOT NULL,
            status TEXT NOT NULL CHECK (status IN ('Active', 'Resolved', 'Superseded')),
            superseded_by TEXT,
            created_seq INTEGER NOT NULL,
            updated_seq INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE INDEX task_entries_by_session ON task_entries (session_id, status);

        CREATE TABLE todo_items (
            item_id TEXT PRIMARY KEY,
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            text TEXT NOT NULL,
            status TEXT NOT NULL CHECK (status IN ('Open', 'InProgress', 'Done', 'Cancelled')),
            position INTEGER NOT NULL,
            created_seq INTEGER NOT NULL,
            updated_seq INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE INDEX todo_items_by_session ON todo_items (session_id, status);

        CREATE TABLE memory_docs (
            scope_key TEXT PRIMARY KEY,
            version INTEGER NOT NULL CHECK (version >= 1),
            digest BLOB NOT NULL CHECK (length(digest) = 32),
            active_entries INTEGER NOT NULL CHECK (active_entries BETWEEN 0 AND 40),
            updated_seq INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE TABLE episodes (
            episode_id TEXT PRIMARY KEY,
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            title TEXT NOT NULL,
            state TEXT NOT NULL CHECK (state IN ('Open', 'Closed')),
            outcome TEXT CHECK (outcome IS NULL OR outcome IN ('Completed', 'Partial', 'Failed', 'Abandoned')),
            claims TEXT,
            claim_count INTEGER NOT NULL DEFAULT 0 CHECK (claim_count BETWEEN 0 AND 20),
            first_seq INTEGER,
            last_seq INTEGER,
            opened_seq INTEGER NOT NULL,
            closed_seq INTEGER,
            CHECK ((state = 'Closed') = (outcome IS NOT NULL))
        ) WITHOUT ROWID;

        CREATE INDEX episodes_by_session ON episodes (session_id, state);

        CREATE TABLE leases (
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            artifact_id TEXT NOT NULL REFERENCES artifacts (artifact_id),
            minutes INTEGER NOT NULL CHECK (minutes BETWEEN 1 AND 1440),
            state TEXT NOT NULL CHECK (state IN ('Active', 'Released', 'Expired')),
            released_by TEXT,
            granted_seq INTEGER NOT NULL,
            expires_utc TEXT NOT NULL,
            closed_seq INTEGER,
            PRIMARY KEY (session_id, artifact_id)
        ) WITHOUT ROWID;

        CREATE TABLE subagents (
            subagent_id TEXT PRIMARY KEY,
            parent_session_id TEXT NOT NULL REFERENCES sessions (session_id),
            parent_op_id TEXT NOT NULL REFERENCES operations (op_id),
            child_session_id TEXT NOT NULL,
            profile TEXT NOT NULL CHECK (profile IN ('Explore', 'Implement')),
            state TEXT NOT NULL CHECK (state IN ('Spawned', 'Running', 'Checkpointed', 'Completed', 'Failed',
                'Cancelled', 'Suspended')),
            run INTEGER NOT NULL DEFAULT 0,
            turns INTEGER NOT NULL DEFAULT 0,
            limit_turns INTEGER NOT NULL CHECK (limit_turns BETWEEN 1 AND 25),
            limit_wall_clock_ms INTEGER NOT NULL CHECK (limit_wall_clock_ms > 0),
            limit_tokens INTEGER NOT NULL CHECK (limit_tokens > 0),
            result_artifact_id TEXT REFERENCES artifacts (artifact_id),
            summary TEXT,
            epoch_last_active INTEGER NOT NULL,
            spawned_seq INTEGER NOT NULL,
            last_seq INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE INDEX subagents_by_parent ON subagents (parent_session_id, state);

        CREATE TABLE subagent_checkpoints (
            subagent_id TEXT NOT NULL REFERENCES subagents (subagent_id),
            checkpoint_no INTEGER NOT NULL,
            run INTEGER NOT NULL,
            turn INTEGER NOT NULL,
            summary TEXT NOT NULL,
            evidence_refs TEXT NOT NULL,
            seq INTEGER NOT NULL,
            PRIMARY KEY (subagent_id, checkpoint_no)
        ) WITHOUT ROWID;

        CREATE TABLE jobs (
            job_id TEXT PRIMARY KEY,
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            op_id TEXT NOT NULL REFERENCES operations (op_id),
            command_digest BLOB NOT NULL CHECK (length(command_digest) = 32),
            state TEXT NOT NULL CHECK (state IN ('Intent', 'Running', 'Exited', 'Unknown')),
            pid INTEGER,
            exit_code INTEGER,
            output_artifact_id TEXT REFERENCES artifacts (artifact_id),
            epoch INTEGER NOT NULL,
            intent_utc TEXT NOT NULL,
            intent_seq INTEGER NOT NULL,
            closed_seq INTEGER
        ) WITHOUT ROWID;

        CREATE INDEX jobs_by_session ON jobs (session_id, state);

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

        CREATE INDEX verification_receipts_by_goal ON verification_receipts (goal_id);
        CREATE INDEX verification_receipts_by_session ON verification_receipts (session_id);

        CREATE TABLE budget_entries (
            reservation_id TEXT PRIMARY KEY,
            goal_id TEXT NOT NULL REFERENCES goals (goal_id),
            class TEXT NOT NULL CHECK (class IN ('Normal', 'Verification')),
            kind TEXT NOT NULL CHECK (kind IN ('ModelRequest', 'ToolCall')),
            op_id TEXT REFERENCES operations (op_id),
            turn_id TEXT REFERENCES turns (turn_id),
            reserved_tokens INTEGER NOT NULL CHECK (reserved_tokens >= 0),
            state TEXT NOT NULL CHECK (state IN ('Reserved', 'Settled', 'Unresolved', 'Reviewed')),
            settled_tokens INTEGER,
            reserved_seq INTEGER NOT NULL,
            closed_seq INTEGER
        ) WITHOUT ROWID;

        CREATE INDEX budget_entries_by_goal ON budget_entries (goal_id, state);

        CREATE TABLE compactions (
            compaction_id TEXT PRIMARY KEY,
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            state TEXT NOT NULL CHECK (state IN ('Reserved', 'Activated', 'Abandoned')),
            stream_version INTEGER NOT NULL,
            policy_revision BLOB NOT NULL CHECK (length(policy_revision) = 32),
            profile_id TEXT NOT NULL,
            prompt_digest BLOB NOT NULL CHECK (length(prompt_digest) = 32),
            summary_ref TEXT REFERENCES artifacts (artifact_id),
            cut_seq INTEGER,
            kept_from_seq INTEGER,
            reason TEXT,
            reserved_seq INTEGER NOT NULL,
            closed_seq INTEGER
        ) WITHOUT ROWID;

        CREATE INDEX compactions_by_session ON compactions (session_id, state);

        CREATE TABLE guard_observations (
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            observation_seq INTEGER NOT NULL,
            tool TEXT NOT NULL,
            args_digest BLOB NOT NULL CHECK (length(args_digest) = 32),
            target_revision BLOB CHECK (target_revision IS NULL OR length(target_revision) = 32),
            result_digest BLOB CHECK (result_digest IS NULL OR length(result_digest) = 32),
            observed_utc TEXT NOT NULL,
            blocked INTEGER NOT NULL CHECK (blocked IN (0, 1)),
            cleared_seq INTEGER,
            PRIMARY KEY (session_id, observation_seq)
        ) WITHOUT ROWID;
        """;
}
