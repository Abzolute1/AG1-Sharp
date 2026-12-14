using System.Globalization;
using System.Text;

namespace Ag1.LiveSmoke;

/// <summary>
/// The extended run's scenarios (<c>--extended</c>), in the order they run, each with its own cap of requests and weighted tokens
/// (<see cref="ScenarioCap"/>). The caps are sized at about twice what each is expected to spend; the run's budget is the hard
/// ceiling over all of them (at most <see cref="GateLimits.ExtendedBudgetCap"/>).
/// </summary>
internal static class ExtendedPlan
{
    /// <summary>Each scenario: its letter, what it checks, and its cap.</summary>
    public static IReadOnlyList<(string Id, string Title, int Requests, long Tokens)> Scenarios { get; } =
    [
        ("g", "reasoning survives between requests", 8, 40_000),
        ("h", "a result reduced to a stub and fetched back", 22, 90_000),
        ("i", "compaction with a real summary", 12, 90_000),
        ("j", "working-state tools unprompted (observation)", 12, 40_000),
        ("k", "a subagent with a real model", 14, 50_000),
        ("l", "a goal that completes on evidence", 14, 60_000),
        ("m", "a web fetch through the Host's egress", 4, 25_000),
    ];

    /// <summary>A fresh cap for scenario <paramref name="id"/>.</summary>
    public static ScenarioCap Cap(string id)
    {
        (string _, string _, int requests, long tokens) = Scenarios.Single(one => string.Equals(one.Id, id, StringComparison.Ordinal));
        return new ScenarioCap(requests, tokens);
    }

    /// <summary>The title of scenario <paramref name="id"/>.</summary>
    public static string Title(string id) => Scenarios.Single(one => string.Equals(one.Id, id, StringComparison.Ordinal)).Title;

    /// <summary>The lines the plan adds for an extended run.</summary>
    public static string Lines()
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"  EXTENDED: scenarios g to m; hard ceiling {GateLimits.ExtendedBudgetCap:N0} weighted tokens ({GateLimits.Usd(GateLimits.CeilingUsd(GateLimits.ExtendedBudgetCap))} if every token were priced as output); the run's budget above is what binds\n");
        text.Append(CultureInfo.InvariantCulture, $"  h and i talk to the profile {GateLimits.SmallWindowProfile}: the same model, effort and key, a context window of {GateLimits.SmallWindow:N0} tokens\n");
        foreach ((string id, string title, int requests, long tokens) in Scenarios)
        {
            text.Append(CultureInfo.InvariantCulture, $"  cap {id}: {requests,2} requests, {tokens,7:N0} weighted tokens  {title}\n");
        }

        return text.ToString().TrimEnd('\n');
    }
}
