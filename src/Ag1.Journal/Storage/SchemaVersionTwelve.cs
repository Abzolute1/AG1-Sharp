namespace Ag1.Journal.Storage;

/// <summary>
/// Journal schema version 12 (the access levels of 2026-12-03): a session's level Standard or Full access is kept in a column of
/// its own, <c>access</c>, since the <c>mode</c> column's check admits only the three modes of version 5 and a check is not
/// changed in place. A session has a value in at most one of the two; <see cref="SessionTable"/> reads whichever is set. Only a
/// column is added, with no default: no row an earlier version wrote changes. Kept apart from <see cref="JournalSchema"/> for
/// length; that type applies it after version 11.
/// </summary>
internal static class SchemaVersionTwelve
{
    /// <summary>The migration from version 11.</summary>
    public const string Script = """
        ALTER TABLE sessions ADD COLUMN access TEXT CHECK (access IS NULL OR access IN ('Standard', 'FullAccess'));
        """;
}
