namespace Ag1.Journal.Storage;

/// <summary>
/// Journal schema version 11 (the cost meter of 2026-12-03): <c>usage_days</c>, what the model requests of each session used and cost,
/// summed per day, session, provider, model and currency from <c>turn.model_usage</c>. A read of usage reads these sums, whose number
/// grows with the days and sessions there are, never with the requests made. Only adds; kept apart from <see cref="JournalSchema"/> for
/// length, which applies it after version 10.
/// </summary>
internal static class SchemaVersionEleven
{
    /// <summary>The migration from version 10.</summary>
    public const string Script = """
        CREATE TABLE usage_days (
            day TEXT NOT NULL,
            session_id TEXT NOT NULL REFERENCES sessions (session_id),
            root_session_id TEXT NOT NULL REFERENCES sessions (session_id),
            provider TEXT NOT NULL,
            model TEXT NOT NULL,
            currency TEXT NOT NULL,
            requests INTEGER NOT NULL CHECK (requests > 0),
            fresh_input INTEGER NOT NULL CHECK (fresh_input >= 0),
            cache_read INTEGER NOT NULL CHECK (cache_read >= 0),
            cache_write INTEGER NOT NULL CHECK (cache_write >= 0),
            output INTEGER NOT NULL CHECK (output >= 0),
            reasoning INTEGER NOT NULL CHECK (reasoning >= 0),
            cost_picos INTEGER NOT NULL CHECK (cost_picos >= 0),
            priced_requests INTEGER NOT NULL CHECK (priced_requests >= 0),
            free_requests INTEGER NOT NULL CHECK (free_requests >= 0),
            at_most_requests INTEGER NOT NULL CHECK (at_most_requests >= 0),
            last_utc TEXT NOT NULL,
            CHECK (priced_requests + free_requests <= requests),
            PRIMARY KEY (day, session_id, provider, model, currency)
        ) WITHOUT ROWID;

        CREATE INDEX usage_days_by_root ON usage_days (root_session_id, day);
        CREATE INDEX usage_days_by_session ON usage_days (session_id, day);
        """;
}
