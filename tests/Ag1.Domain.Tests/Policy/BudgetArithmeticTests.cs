using Ag1.Domain.Policy;

namespace Ag1.Domain.Tests.Policy;

/// <summary>
/// The fixed numbers of the budget ledger (design spec P4.4 contract 11, F-6): the verification reserve is 15 %
/// of each limit rounded up, so ordinary work can never take a fraction of it, and ordinary work may spend the rest.
/// </summary>
public sealed class BudgetArithmeticTests
{
    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(4, 1, 3)]
    [InlineData(7, 2, 5)]
    [InlineData(20, 3, 17)]
    [InlineData(300, 45, 255)]
    [InlineData(2_000_000, 300_000, 1_700_000)]
    [InlineData(14_400_000, 2_160_000, 12_240_000)]
    public void The_reserve_is_fifteen_percent_rounded_up_and_ordinary_work_spends_the_rest(long limit, long reserve, long ceiling)
    {
        Assert.Equal(reserve, BudgetArithmetic.ReserveOf(limit));
        Assert.Equal(ceiling, BudgetArithmetic.NormalCeiling(limit));
    }

    [Theory]
    [InlineData(1_000, 100, 0, 1_100)]
    [InlineData(150_000, 2_000, 140_000, 10_000 + 2_000 + 14_000)]
    [InlineData(150_000, 2_000, 140_001, 9_999 + 2_000 + 14_001)]
    [InlineData(100, 0, 100, 10)]
    [InlineData(100, 5, 500, 10 + 5)]
    [InlineData(100, 5, -3, 105)]
    public void A_request_is_charged_its_uncached_input_and_its_output_in_full_and_its_cache_reads_at_a_tenth_rounded_up(long input, long output, long cached, long charged)
    {
        // Audit of 2026-12-02, G4: before it a cache read cost as much as new input, and a goal of 2,000,000 tokens
        // exhausted after some 15 to 35 requests of a large context the provider mostly read from its cache.
        Assert.Equal(charged, BudgetArithmetic.Charge(input, output, cached));
        Assert.True(BudgetArithmetic.Charge(input, output, cached) <= input + output);
    }

    [Fact]
    public void A_model_request_reserves_a_margin_of_2048_and_a_goal_stalls_on_its_fourth_unresolved_request()
    {
        Assert.Equal(2_048, BudgetArithmetic.Margin);
        Assert.Equal(3, BudgetArithmetic.MaxUnresolved);
        Assert.Equal(15, BudgetArithmetic.ReservePercent);
    }
}
