namespace Ag1.Journal.Storage;

/// <summary>
/// Journal schema version 14 (row D-P8-124, 2026-12-05): a subagent has no limit of its own unless its parent gave it <c>turns</c>,
/// and <c>subagent.spawned</c> journals "no limit" as the largest value of each limit's type, as a goal's budgets do. The
/// <c>subagents</c> table's <c>limit_turns</c> admits only 1 to 25 since version 6, and a check is not changed in place, so a column
/// of its own, <c>limit_turns_none</c>, says that a child has no limit of turns; <see cref="SubagentTable"/> then keeps the largest
/// limit a parent may give in <c>limit_turns</c> and reads the child's turns as unlimited. Time and tokens already admit any positive
/// value. Only a column is added, with a default that says what every earlier row meant: no row an earlier version wrote changes, and
/// a child spawned under 12 turns, 300 seconds and 200,000 tokens keeps them. The version also makes a build that would refuse such a
/// spawn refuse the journal by its version instead. Kept apart from <see cref="JournalSchema"/> for length; that type applies it after
/// version 13.
/// </summary>
internal static class SchemaVersionFourteen
{
    /// <summary>The migration from version 13.</summary>
    public const string Script = """
        ALTER TABLE subagents ADD COLUMN limit_turns_none INTEGER NOT NULL DEFAULT 0 CHECK (limit_turns_none IN (0, 1));
        """;
}
