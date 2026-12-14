namespace Ag1.Journal.Storage;

/// <summary>
/// Journal schema version 16 (2026-12-10, plan-first slices 2 to 6): a goal may record the files it names as its specification and
/// that a plan passing the harness's checks is accepted by rule; a plan is drafted (<c>plan.drafted</c>), revised with a reason
/// (<c>plan.revised</c>) and each step's check recorded (<c>plan.step_checked</c>). Two tables are added: <c>goal_plan_rules</c>, a goal
/// whose plan is accepted by rule, and <c>plan_revisions</c>, each version of an accepted plan after its first. No existing table or
/// row changes: an earlier journal reads as it did, its goals asked of the owner and its plans at version 1. Kept apart from
/// <see cref="JournalSchema"/> for length; that type applies it after version 15.
/// </summary>
internal static class SchemaVersionSixteen
{
    /// <summary>The migration from version 15.</summary>
    public const string Script = """
        CREATE TABLE goal_plan_rules (
            goal_id TEXT PRIMARY KEY REFERENCES goals (goal_id)
        ) WITHOUT ROWID;

        CREATE TABLE plan_revisions (
            plan_id TEXT NOT NULL REFERENCES plans (plan_id),
            version INTEGER NOT NULL CHECK (version >= 2),
            plan_digest BLOB NOT NULL CHECK (length(plan_digest) = 32),
            reason TEXT NOT NULL,
            revised_seq INTEGER NOT NULL,
            PRIMARY KEY (plan_id, version)
        ) WITHOUT ROWID;
        """;
}
