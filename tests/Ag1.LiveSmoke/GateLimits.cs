using System.Globalization;

namespace Ag1.LiveSmoke;

/// <summary>
/// The fixed limits of the live smoke gate (design spec §10.5), as the owner approved the run on 2026-12-03: Claude Sonnet 5.5 at
/// effort <c>high</c> and nothing else, a small token budget, a few requests, a modest output limit. Prices are Anthropic's list
/// prices for Claude Sonnet 5.5 as the <c>claude-api</c> skill gives them (model table cached 2026-11-03; prompt caching guide):
/// input 2.00 USD, output 10.00 USD, a 5-minute cache write 1.25 times input (2.50 USD) and a cache read 0.10 USD, per million tokens.
/// </summary>
internal static class GateLimits
{
    /// <summary>The one model the gate talks to.</summary>
    public const string Model = "claude-sonnet-5-5";

    /// <summary>The one effort it asks for.</summary>
    public const string Effort = "high";

    /// <summary>The environment variable that opts in, and the value it must have.</summary>
    public const string OptInVariable = "AG1S_LIVE", OptInValue = "1";

    /// <summary>The budget the runbook proposes, in weighted tokens (see <see cref="TokenBudget"/>).</summary>
    public const long ProposedBudget = 80_000;

    /// <summary>The largest budget the gate takes: a ceiling of 1.00 USD.</summary>
    public const long BudgetCap = 100_000;

    /// <summary>The most model requests of one run, and the most anyone may ask for.</summary>
    public const int DefaultMaxRequests = 14, MaxRequestsCap = 20;

    /// <summary>The extended run's (<c>--extended</c>) largest budget: a hard ceiling of 3.00 USD.</summary>
    public const long ExtendedBudgetCap = 300_000;

    /// <summary>The extended run's request limit unless told otherwise, and the most anyone may ask for.</summary>
    public const int ExtendedDefaultMaxRequests = 90, ExtendedMaxRequestsCap = 100;

    /// <summary>
    /// The context window of the profile scenarios h and i talk to: the product refuses a head above half the target
    /// (<c>ContextAssembler.RequireRoom</c>), and the target is 62 % of the window at this size (<c>ContextBudget.From</c>). The head
    /// is 7,821 tokens by the product's estimate and the API counted about 1.24 times that in the first run, which the session's
    /// calibration learns; the smallest window that holds that head is about 31,300 tokens. This one holds a head up to 11,160
    /// estimated tokens: a calibration up to 1.43, a margin of 15 % over the one measured.
    /// </summary>
    public const int SmallWindow = 36_000;

    /// <summary>The id of that profile, in the gate's own data folder only.</summary>
    public const string SmallWindowProfile = "live-smoke-small-window";

    /// <summary>The output limit of every request, and the most anyone may ask for.</summary>
    public const int DefaultMaxTokens = 4_096, MaxTokensCap = 8_192;

    /// <summary>List prices in USD per million tokens.</summary>
    public const decimal InputPrice = 2.00m, OutputPrice = 10.00m, CacheWritePrice = 2.50m, CacheReadPrice = 0.10m;

    /// <summary>Where the prices come from.</summary>
    public const string PriceSource = "Anthropic list prices for claude-sonnet-5-5 as the claude-api skill states them (model table cached 2026-11-03, prompt caching guide)";

    /// <summary>
    /// The most a run with <paramref name="budget"/> can cost: every weighted token priced as an output token, the dearest kind. Input,
    /// cache writes and cache reads (counted at a tenth) all cost less per weighted token than that.
    /// </summary>
    public static decimal CeilingUsd(long budget) => budget * OutputPrice / 1_000_000m;

    /// <summary>What <paramref name="usage"/> costs at list price.</summary>
    public static decimal CostUsd(UsageFigures usage) =>
        ((usage.Input * InputPrice) + (usage.CacheCreation * CacheWritePrice) + (usage.CacheRead * CacheReadPrice) + (usage.Output * OutputPrice)) / 1_000_000m;

    /// <summary>A dollar amount as the summary shows it.</summary>
    public static string Usd(decimal amount) => amount.ToString("0.0000", CultureInfo.InvariantCulture) + " USD";
}
