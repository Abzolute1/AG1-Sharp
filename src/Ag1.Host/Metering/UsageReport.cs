using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Journal.Rows;

namespace Ag1.Host.Metering;

/// <summary>
/// The cost meter's sums, put together for <c>usage.read</c> (2026-12-03): the total, each session with its subagents, each day and
/// each model, from the journal's rows per day, session, provider, model and currency.
/// </summary>
internal static class UsageReport
{
    /// <summary>The answer for <paramref name="rows"/>, counted from <paramref name="since"/> to <paramref name="until"/>.</summary>
    public static UsageBody Of(IReadOnlyList<UsageDayRow> rows, string since, string until, UsageLimitsBody limits, UsageNames? names = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        UsageNames named = names ?? UsageNames.Shipped;
        List<UsageSessionBody> sessions = [.. rows
            .GroupBy(static row => row.RootSessionId)
            .OrderByDescending(static group => group.Max(static row => row.LastUtc))
            .Select(static group => new UsageSessionBody(
                group.Key,
                Total(group),
                Total(group.Where(row => row.SessionId == group.Key)),
                [.. group.Where(row => row.SessionId != group.Key)
                    .GroupBy(static row => row.SessionId)
                    .OrderBy(static child => child.Key.Value)
                    .Select(static child => new UsageSubagentBody(child.Key, Total(child)))]))];
        List<UsageDayBody> days = [.. rows.GroupBy(static row => row.Day, StringComparer.Ordinal).OrderBy(static group => group.Key, StringComparer.Ordinal).Select(static group => new UsageDayBody(group.Key, Total(group)))];
        List<UsageModelBody> models = [.. rows
            .GroupBy(static row => (row.Provider, row.Model))
            .Select(group => Named(named, new UsageModelBody(group.Key.Provider, group.Key.Model, Total(group))))
            .OrderByDescending(static model => model.Total.Costs.Sum(static cost => cost.Picos))
            .ThenByDescending(static model => model.Total.Requests)
            .ThenBy(static model => model.Provider, StringComparer.Ordinal)
            .ThenBy(static model => model.Model, StringComparer.Ordinal)];
        return new UsageBody(since, until, Total(rows), sessions, days, models, limits);
    }

    /// <summary>The usage of one model request (<c>usage.changed</c>), with the names a person reads.</summary>
    public static UsageChangedBody Changed(Ag1.Domain.Ids.SessionId session, ModelUsageRecorded usage, UsageNames? names)
    {
        ArgumentNullException.ThrowIfNull(usage);
        (string provider, string model) = (names ?? UsageNames.Shipped).Of(usage.Provider, usage.Model);
        return new UsageChangedBody(session, usage.TurnId, usage.Provider, usage.Model, Total(usage), model, provider);
    }

    private static UsageModelBody Named(UsageNames names, UsageModelBody body)
    {
        (string provider, string model) = names.Of(body.Provider, body.Model);
        return body with { ModelName = model, ProviderName = provider };
    }

    /// <summary>What <paramref name="rows"/> used and cost together.</summary>
    public static UsageTotalBody Total(IEnumerable<UsageDayRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        UsageDayRow[] all = [.. rows];
        UsageCostBody[] costs = [.. all
            .Where(static row => row.Currency.Length > 0 && row.PricedRequests > 0)
            .GroupBy(static row => row.Currency, StringComparer.Ordinal)
            .OrderBy(static group => group.Key, StringComparer.Ordinal)
            .Select(static group => Cost(group.Key, group.Sum(static row => row.CostPicos)))];
        return new UsageTotalBody(
            all.Sum(static row => row.Requests),
            all.Sum(static row => row.FreshInput),
            all.Sum(static row => row.CacheRead),
            all.Sum(static row => row.CacheWrite),
            all.Sum(static row => row.Output),
            all.Sum(static row => row.Reasoning),
            costs,
            all.Sum(static row => row.Unpriced),
            all.Sum(static row => row.FreeRequests),
            all.Any(static row => row.AtMostRequests > 0));
    }

    /// <summary>What one recorded request used and cost, for <c>usage.changed</c>.</summary>
    public static UsageTotalBody Total(ModelUsageRecorded usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        bool priced = usage.CostPicos is not null && !usage.Free;
        return new UsageTotalBody(
            1,
            usage.FreshInput,
            usage.CacheRead,
            usage.CacheWrite,
            usage.Output,
            usage.Reasoning,
            priced ? [Cost(usage.Currency!, usage.CostPicos!.Value)] : [],
            priced || usage.Free ? 0 : 1,
            usage.Free ? 1 : 0,
            priced && usage.AtMost);
    }

    /// <summary>A cost of <paramref name="picos"/> in <paramref name="currency"/>.</summary>
    public static UsageCostBody Cost(string currency, long picos) => new(currency, UsageMoney.Amount(picos), picos);

    /// <summary>The picos the priced rows of <paramref name="currency"/> cost.</summary>
    public static long Spent(IEnumerable<UsageDayRow> rows, string currency) =>
        rows.Where(row => string.Equals(row.Currency, currency, StringComparison.Ordinal)).Sum(static row => row.CostPicos);
}
