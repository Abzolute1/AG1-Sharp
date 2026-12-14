using Ag1.LiveSmoke;

namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>
/// The live smoke gate's budget arithmetic: weighted tokens (uncached input and cache writes whole, cache reads a tenth, output
/// whole), a reservation of the most the next request could cost, and charges from what the provider reported.
/// </summary>
public sealed class TokenBudgetTests
{
    [Fact]
    public void Cache_reads_weigh_a_tenth_rounded_up_and_everything_else_in_full()
    {
        Assert.Equal(100 + 2_000 + 1_001 + 300, TokenBudget.Weighted(new UsageFigures(Input: 100, Output: 300, CacheCreation: 2_000, CacheRead: 10_001)));
        Assert.Equal(1, TokenBudget.Weighted(new UsageFigures(0, 0, 0, 1)));
        Assert.Equal(0.0105m, GateLimits.CostUsd(new UsageFigures(Input: 1_000, Output: 500, CacheCreation: 1_000, CacheRead: 10_000)));
    }

    [Fact]
    public void Before_anything_is_counted_a_request_reserves_a_token_per_byte_and_its_max_tokens()
    {
        var budget = new TokenBudget(100_000, 5);

        Assert.Null(budget.TryOpen(new byte[30_000], 4_096, out long reserved));
        Assert.Equal(34_096, reserved);
    }

    [Fact]
    public void After_a_count_the_reservation_is_that_prompt_and_output_and_every_new_byte()
    {
        var budget = new TokenBudget(100_000, 5);
        byte[] first = [.. Enumerable.Repeat((byte)'a', 1_000)];
        byte[] second = [.. first, .. Enumerable.Repeat((byte)'b', 300)];
        Assert.Null(budget.TryOpen(first, 500, out long reserved));
        budget.Close(first, 500, reserved, new UsageFigures(Input: 50, Output: 120, CacheCreation: 200, CacheRead: 0), complete: true, refusedBeforeGenerating: false);

        Assert.Equal(50 + 200 + 120 + 300 + 500, budget.Reservation(second, 500));
        Assert.Equal(370, budget.Spent);
    }

    [Fact]
    public void A_request_that_could_pass_the_budget_is_refused_and_nothing_is_reserved()
    {
        var budget = new TokenBudget(10_000, 5);

        string? refused = budget.TryOpen(new byte[6_000], 4_096, out long reserved);

        Assert.Contains("budget: 0 of 10000", refused, StringComparison.Ordinal);
        Assert.Equal(10_096, reserved);
        Assert.Equal((0, 0L), (budget.Sent, budget.Spent));
        Assert.Null(budget.TryOpen(new byte[5_000], 4_096, out _));
    }

    [Fact]
    public void One_request_at_a_time_and_never_more_than_the_limit()
    {
        var budget = new TokenBudget(100_000, 2);
        Assert.Null(budget.TryOpen(new byte[10], 10, out long first));

        Assert.Contains("in flight", budget.TryOpen(new byte[10], 10, out _), StringComparison.Ordinal);
        budget.Close(new byte[10], 10, first, new UsageFigures(10, 10, 0, 0), complete: true, refusedBeforeGenerating: false);
        Assert.Null(budget.TryOpen(new byte[10], 10, out long second));
        budget.Close(new byte[10], 10, second, new UsageFigures(10, 10, 0, 0), complete: true, refusedBeforeGenerating: false);
        Assert.Contains("2 requests", budget.TryOpen(new byte[10], 10, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void Output_cut_short_is_charged_at_max_tokens_and_a_failure_without_usage_at_its_reservation()
    {
        var budget = new TokenBudget(100_000, 5);
        Assert.Null(budget.TryOpen(new byte[100], 4_096, out long cut));
        long cancelled = budget.Close(new byte[100], 4_096, cut, new UsageFigures(Input: 10, Output: 3, CacheCreation: 0, CacheRead: 1_000), complete: false, refusedBeforeGenerating: false);
        Assert.Null(budget.TryOpen(new byte[100], 4_096, out long lost));
        long failed = budget.Close(new byte[100], 4_096, lost, usage: null, complete: false, refusedBeforeGenerating: false);
        Assert.Null(budget.TryOpen(new byte[100], 4_096, out long rejected));
        long free = budget.Close(new byte[100], 4_096, rejected, usage: null, complete: false, refusedBeforeGenerating: true);

        Assert.Equal(10 + 100 + 4_096, cancelled);
        Assert.Equal(lost, failed);
        Assert.Equal(0, free);
        Assert.Equal(cancelled + failed, budget.Spent);
        Assert.False(budget.Exceeded);
    }

    [Fact]
    public void Usage_of_one_response_is_cumulative()
    {
        var start = new UsageFigures(Input: 10, Output: 1, CacheCreation: 300, CacheRead: 9_000, Ephemeral5m: 300, Ephemeral1h: 0);

        UsageFigures end = start.Merge(new UsageFigures(Input: 0, Output: 250, CacheCreation: 0, CacheRead: 0));

        Assert.Equal(new UsageFigures(10, 250, 300, 9_000, 300, 0), end);
        Assert.Equal(9_310, end.Prompt);
    }
}
