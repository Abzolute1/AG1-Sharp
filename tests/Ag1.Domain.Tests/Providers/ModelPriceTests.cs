using Ag1.Domain.Providers.Pricing;

namespace Ag1.Domain.Tests.Providers;

/// <summary>
/// The cost meter's prices (2026-12-03): a cost is the tokens of each kind times the rate in force, exact to a millionth of a millionth
/// of the currency; a long prompt is priced whole at its tier; off-peak rates hold only for a request that began and ended off peak,
/// and a request that touched a peak hour costs at most the peak price; a rate that is not known makes the cost unknown, never 0.
/// </summary>
public sealed class ModelPriceTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    // Claude Opus 5.5 as read on 2026-12-03: $4 in, $20 out, $0.20 cache read, $5 and $8 cache writes.
    private static readonly ModelPrice Opus = new("USD", [new PricePeriod(null, null, Rates(4, 20, 0.20m, 5, 8))]);

    [Fact]
    public void A_cost_is_each_kind_of_token_times_its_rate_exactly()
    {
        var tokens = UsageTokens.Of(input: 12_000, cached: 4_000, written: 7_000, writtenLong: 1_000, output: 1_186, reasoning: 1_024);

        PriceQuote quote = Opus.Quote(tokens, Noon, Noon.AddSeconds(5))!;

        // 1,000 fresh x $4 + 4,000 read x $0.20 + 6,000 written x $5 + 1,000 written for an hour x $8 + 1,186 out x $20, per million.
        Assert.Equal((1_000L, 4_000L, 7_000L, 1_000L, 1_186L, 1_024L), (tokens.FreshInput, tokens.CacheRead, tokens.CacheWrite, tokens.CacheWriteLong, tokens.Output, tokens.Reasoning));
        Assert.Equal(4_000_000_000L + 800_000_000L + 30_000_000_000L + 8_000_000_000L + 23_720_000_000L, quote.CostPicos);
        Assert.False(quote.AtMost);
        Assert.Equal(Opus.Periods[0].Rates, quote.Rates);
    }

    [Fact]
    public void A_part_reported_larger_than_its_whole_is_cut_to_it()
    {
        UsageTokens tokens = UsageTokens.Of(input: 100, cached: 150, written: 10, writtenLong: 20, output: 5, reasoning: 9);

        Assert.Equal(new UsageTokens(0, 100, 0, 0, 5, 5), tokens);
    }

    [Fact]
    public void A_long_prompt_is_priced_whole_at_its_tier_and_one_at_the_threshold_is_not()
    {
        var haiku = new ModelPrice("USD", [new PricePeriod(null, null, Rates(0.10m, 0.50m, 0.01m, 0.125m, 0.20m), new PriceTier(100_000, Rates(0.50m, 2.50m, 0.05m, 0.625m, 1)))]);

        PriceQuote at = haiku.Quote(UsageTokens.Of(100_000, 60_000, 0, 0, 10, 0), Noon, Noon)!;
        PriceQuote above = haiku.Quote(UsageTokens.Of(100_001, 60_000, 0, 0, 10, 0), Noon, Noon)!;

        Assert.Equal((40_000L * 100_000) + (60_000L * 10_000) + (10L * 500_000), at.CostPicos);
        Assert.Equal((40_001L * 500_000) + (60_000L * 50_000) + (10L * 2_500_000), above.CostPicos);
    }

    [Fact]
    public void Off_peak_rates_hold_only_for_a_request_wholly_off_peak_and_a_peak_hour_costs_at_most_the_peak_price()
    {
        var deepSeek = new ModelPrice("USD", [new PricePeriod(null, null, Rates(0.30m, 1.20m, 0.006m), OffPeak: new OffPeakRule(Rates(0.15m, 0.60m, 0.003m), [new PeakHours(1, 4), new PeakHours(6, 10)], WeekdaysOnly: true))]);
        UsageTokens tokens = UsageTokens.Of(1_000, 0, 0, 0, 100, 0);
        var thursdayNoon = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        var thursdayPeak = new DateTimeOffset(2026, 12, 3, 7, 30, 0, TimeSpan.Zero);
        var saturdayPeakHour = new DateTimeOffset(2026, 12, 5, 7, 30, 0, TimeSpan.Zero);

        PriceQuote off = deepSeek.Quote(tokens, thursdayNoon, thursdayNoon.AddMinutes(1))!;
        PriceQuote peak = deepSeek.Quote(tokens, thursdayPeak, thursdayPeak.AddMinutes(1))!;
        PriceQuote crossing = deepSeek.Quote(tokens, thursdayPeak.AddHours(2).AddMinutes(29), thursdayPeak.AddHours(2).AddMinutes(31))!;
        PriceQuote weekend = deepSeek.Quote(tokens, saturdayPeakHour, saturdayPeakHour.AddMinutes(1))!;

        Assert.Equal(((1_000L * 150_000) + (100L * 600_000), false), (off.CostPicos, off.AtMost));
        Assert.Equal(((1_000L * 300_000) + (100L * 1_200_000), true), (peak.CostPicos, peak.AtMost));
        Assert.True(crossing.AtMost);
        Assert.Equal((off.CostPicos, false), (weekend.CostPicos, weekend.AtMost));
    }

    [Fact]
    public void A_price_change_on_a_day_is_followed_and_a_request_across_it_costs_at_most_the_dearer()
    {
        var flash = new ModelPrice("USD", [
            new PricePeriod(null, new DateOnly(2026, 12, 31), Rates(0.75m, 3.75m, 0.075m)),
            new PricePeriod(new DateOnly(2027, 1, 1), null, Rates(1.50m, 7.50m, 0.15m))]);
        UsageTokens tokens = UsageTokens.Of(1_000_000, 0, 0, 0, 0, 0);
        var lastMinute = new DateTimeOffset(2026, 12, 31, 23, 59, 30, TimeSpan.Zero);

        Assert.Equal(750_000_000_000L, flash.Quote(tokens, Noon, Noon)!.CostPicos);
        Assert.Equal(1_500_000_000_000L, flash.Quote(tokens, lastMinute.AddMinutes(1), lastMinute.AddMinutes(2))!.CostPicos);
        Assert.Equal((1_500_000_000_000L, true), (flash.Quote(tokens, lastMinute, lastMinute.AddMinutes(1))!.CostPicos, flash.Quote(tokens, lastMinute, lastMinute.AddMinutes(1))!.AtMost));
    }

    [Fact]
    public void An_unknown_rate_the_request_needs_makes_its_cost_unknown_and_one_it_does_not_need_does_not()
    {
        var noWrites = new ModelPrice("USD", [new PricePeriod(null, null, Rates(2, 10, 0.10m))]);

        Assert.Null(noWrites.Quote(UsageTokens.Of(1_000, 0, 500, 0, 10, 0), Noon, Noon));
        Assert.Equal((500L * 2_000_000) + (10L * 10_000_000), noWrites.Quote(UsageTokens.Of(500, 0, 0, 0, 10, 0), Noon, Noon)!.CostPicos);
        Assert.Null(new ModelPrice("USD", [new PricePeriod(new DateOnly(2027, 1, 1), null, Rates(1, 1))]).Quote(UsageTokens.Of(1, 0, 0, 0, 1, 0), Noon, Noon));
    }

    [Fact]
    public void A_free_model_costs_nothing_exactly()
    {
        PriceQuote quote = ModelPrice.Nothing.Quote(UsageTokens.Of(50_000, 0, 0, 0, 2_000, 0), Noon, Noon)!;

        Assert.Equal((0L, false), (quote.CostPicos, quote.AtMost));
    }

    [Fact]
    public void A_price_per_million_becomes_a_whole_rate_and_one_with_more_than_six_decimals_is_refused()
    {
        Assert.Equal(6_000L, TokenRates.Of(0.006m));
        Assert.Equal(2_500_000L, TokenRates.Of(2.50m));
        Assert.Null(TokenRates.Of(null));
        Assert.Throws<ArgumentOutOfRangeException>(static () => TokenRates.Of(0.0000001m));
        Assert.Throws<ArgumentOutOfRangeException>(static () => TokenRates.Of(-1m));
    }

    [Fact]
    public void A_price_with_overlapping_periods_a_bad_currency_or_bad_peak_hours_is_named()
    {
        Assert.Null(Opus.Check());
        Assert.Equal("its currency is three capital letters", new ModelPrice("usd", Opus.Periods).Check());
        Assert.Equal("two periods overlap", new ModelPrice("USD", [new PricePeriod(null, new DateOnly(2027, 1, 1), Rates(1, 1)), new PricePeriod(new DateOnly(2027, 1, 1), null, Rates(1, 1))]).Check());
        Assert.Equal("peak hours run within a day", new ModelPrice("USD", [new PricePeriod(null, null, Rates(1, 1), OffPeak: new OffPeakRule(Rates(1, 1), [new PeakHours(10, 6)], true))]).Check());
    }

    private static TokenRates Rates(decimal input, decimal output, decimal? read = null, decimal? write = null, decimal? writeLong = null) =>
        new(TokenRates.Of(input), TokenRates.Of(output), TokenRates.Of(read), TokenRates.Of(write), TokenRates.Of(writeLong));
}
