using System.Globalization;

namespace Ag1.Kernel.Tests.Context.Sweep;

/// <summary>What one session of the sweep measured.</summary>
/// <param name="Window">The model's window.</param>
/// <param name="Mode">The working memory.</param>
/// <param name="Turns">The prompts.</param>
/// <param name="Requests">The requests sent.</param>
/// <param name="Rewrites">The rewrites the scheduler made.</param>
/// <param name="Summaries">The summaries taken.</param>
/// <param name="Fetches">The fetch-backs the scripted model needed.</param>
/// <param name="CacheKept">The share of the requests' tokens the provider's cache held.</param>
/// <param name="MeanView">The mean tokens in view.</param>
/// <param name="P95View">The 95th percentile of the tokens in view.</param>
/// <param name="MaxView">The most tokens in view.</param>
/// <param name="Ceiling">The ceiling at the end.</param>
internal sealed record SweepResult(int Window, string Mode, int Turns, int Requests, int Rewrites, int Summaries, int Fetches, decimal CacheKept, long MeanView, long P95View, long MaxView, long Ceiling)
{
    /// <summary>Rewrites per 100 prompts.</summary>
    public decimal RewritesPer100 => Rewrites * 100m / Turns;

    /// <summary>Fetch-backs per 100 prompts.</summary>
    public decimal FetchesPer100 => Fetches * 100m / Turns;

    /// <summary>One row of the table.</summary>
    public string Row => string.Create(
        CultureInfo.InvariantCulture,
        $"| {Window / 1000}K | {Mode} | {Ceiling} | {RewritesPer100:0.0} | {CacheKept:P1} | {MeanView} | {P95View} | {MaxView} | {FetchesPer100:0.0} | {Summaries} |");

    /// <summary>The table's head.</summary>
    public const string Head = "| window | mode | ceiling at end | rewrites / 100 prompts | cache kept | mean in view | p95 in view | max in view | fetch-backs / 100 prompts | summaries |\n|---|---|---|---|---|---|---|---|---|---|";
}
