using System.Globalization;
using System.Text;

namespace Ag1.LiveSmoke;

/// <summary>
/// The run's spend per scenario, as the summary ends with it: requests, fresh (uncached) input, cache read, cache write, output, the
/// thinking tokens among the output, the cost at list price and the share of the prompt read from the cache; a subagent's and a
/// compaction's requests on rows of their own; and the totals.
/// </summary>
internal static class UsageTable
{
    /// <summary>The table of <paramref name="exchanges"/>.</summary>
    public static string Render(IReadOnlyList<Exchange> exchanges)
    {
        ArgumentNullException.ThrowIfNull(exchanges);
        var text = new StringBuilder();
        text.Append("  scenario     requests  fresh in  cache read  cache write    output  thinking        cost  read share\n");
        foreach (IGrouping<string, Exchange> group in exchanges.GroupBy(static one => string.Equals(one.Role, RequestRoles.Main, StringComparison.Ordinal) ? one.Scenario : one.Scenario + " " + one.Role, StringComparer.Ordinal))
        {
            Row(text, group.Key, [.. group]);
        }

        Row(text, "total", exchanges);
        return text.ToString();
    }

    private static void Row(StringBuilder text, string name, IReadOnlyList<Exchange> rows)
    {
        long fresh = rows.Sum(static one => one.Usage?.Input ?? 0);
        long read = rows.Sum(static one => one.Usage?.CacheRead ?? 0);
        long write = rows.Sum(static one => one.Usage?.CacheCreation ?? 0);
        long output = rows.Sum(static one => one.Usage?.Output ?? 0);
        long thinking = rows.Sum(static one => one.ThinkingTokens ?? 0);
        long prompt = fresh + read + write;
        string share = prompt == 0 ? "-" : ((double)read / prompt).ToString("P0", CultureInfo.InvariantCulture);
        text.Append(CultureInfo.InvariantCulture, $"  {name,-12} {rows.Count(static one => one.Refused is null),8} {fresh,9:N0} {read,11:N0} {write,12:N0} {output,9:N0} {thinking,9:N0} {rows.Sum(static one => one.CostUsd),11:0.0000} {share,11}\n");
    }
}
