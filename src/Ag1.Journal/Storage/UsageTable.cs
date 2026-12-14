using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and adds to <c>usage_days</c> (journal schema 11): the cost meter's sums per day, session, provider, model and currency.</summary>
internal sealed class UsageTable : IDisposable
{
    private const string Columns =
        "day, session_id, root_session_id, provider, model, currency, requests, fresh_input, cache_read, cache_write, output, reasoning, "
        + "cost_picos, priced_requests, free_requests, at_most_requests, last_utc";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _add;
    private readonly SqliteCommand _list;
    private readonly SqliteCommand _listRoot;

    public UsageTable(JournalDatabase database)
    {
        _database = database;
        _add = new SqliteCommand(
            "INSERT INTO usage_days (" + Columns + ") VALUES ($day, $session, $root, $provider, $model, $currency, 1, $fresh, $read, $write, $output, "
            + "$reasoning, $cost, $priced, $free, $atMost, $at) ON CONFLICT (day, session_id, provider, model, currency) DO UPDATE SET "
            + "requests = requests + 1, fresh_input = fresh_input + excluded.fresh_input, cache_read = cache_read + excluded.cache_read, "
            + "cache_write = cache_write + excluded.cache_write, output = output + excluded.output, reasoning = reasoning + excluded.reasoning, "
            + "cost_picos = cost_picos + excluded.cost_picos, priced_requests = priced_requests + excluded.priced_requests, "
            + "free_requests = free_requests + excluded.free_requests, at_most_requests = at_most_requests + excluded.at_most_requests, "
            + "last_utc = excluded.last_utc;",
            database.Connection).Declare("$day", "$session", "$root", "$provider", "$model", "$currency", "$fresh", "$read", "$write", "$output", "$reasoning", "$cost", "$priced", "$free", "$atMost", "$at");
        _list = new SqliteCommand(
            "SELECT " + Columns + " FROM usage_days WHERE day >= $from AND day <= $until ORDER BY day, root_session_id, session_id, provider, model, currency;",
            database.Connection).Declare("$from", "$until");
        _listRoot = new SqliteCommand(
            "SELECT " + Columns + " FROM usage_days WHERE root_session_id = $root AND day >= $from AND day <= $until ORDER BY day, session_id, provider, model, currency;",
            database.Connection).Declare("$root", "$from", "$until");
    }

    /// <summary>Adds one request to the sums of its day, session, provider, model and currency.</summary>
    public void Add(UsageDayRow one) =>
        _database.Use(_add)
            .Bind("$day", one.Day)
            .Bind("$session", one.SessionId)
            .Bind("$root", one.RootSessionId)
            .Bind("$provider", one.Provider)
            .Bind("$model", one.Model)
            .Bind("$currency", one.Currency)
            .Bind("$fresh", one.FreshInput)
            .Bind("$read", one.CacheRead)
            .Bind("$write", one.CacheWrite)
            .Bind("$output", one.Output)
            .Bind("$reasoning", one.Reasoning)
            .Bind("$cost", one.CostPicos)
            .Bind("$priced", one.PricedRequests)
            .Bind("$free", one.FreeRequests)
            .Bind("$atMost", one.AtMostRequests)
            .Bind("$at", one.LastUtc)
            .ExecuteNonQuery();

    /// <summary>The sums of the days from <paramref name="from"/> to <paramref name="until"/>, both included; of one session and its subagents when <paramref name="root"/> is given.</summary>
    public List<UsageDayRow> List(SessionId? root, string from, string until)
    {
        SqliteCommand command = root is { } session ? _database.Use(_listRoot).Bind("$root", session) : _database.Use(_list);
        var rows = new List<UsageDayRow>();
        using SqliteDataReader reader = command.Bind("$from", from).Bind("$until", until).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new UsageDayRow(
                reader.GetString(0),
                reader.GetId<SessionId>(1),
                reader.GetId<SessionId>(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetInt64(6),
                reader.GetInt64(7),
                reader.GetInt64(8),
                reader.GetInt64(9),
                reader.GetInt64(10),
                reader.GetInt64(11),
                reader.GetInt64(12),
                reader.GetInt64(13),
                reader.GetInt64(14),
                reader.GetInt64(15),
                reader.GetInstant(16)));
        }

        return rows;
    }

    public void Dispose()
    {
        _add.Dispose();
        _list.Dispose();
        _listRoot.Dispose();
    }
}
