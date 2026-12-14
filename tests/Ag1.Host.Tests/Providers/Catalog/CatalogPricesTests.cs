using Ag1.Domain.Providers.Pricing;
using Ag1.Host.Providers;
using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Tests.Providers.Catalog;

/// <summary>
/// The cost meter's prices from the shipped catalog (2026-12-03): a merged model carries the price its provider's page stated, with
/// its long-prompt tier, its announced change of price and its off-peak hours; a model the catalog does not price has none.
/// </summary>
public sealed class CatalogPricesTests
{
    private static readonly DateTimeOffset Thursday = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private static ShippedCatalog Shipped => ShippedCatalog.Shipped;

    [Fact]
    public void A_merged_model_carries_its_shipped_price_and_a_request_is_priced_exactly()
    {
        CatalogFile anthropic = Shipped.Find("anthropic")!;
        ModelFacts opus = ModelMerge.Merge(Shipped, anthropic, [new ListedModel("claude-opus-5-5")], complete: true).Single();

        PriceQuote quote = opus.Price!.Quote(UsageTokens.Of(1_000_000, 0, 0, 0, 1_000_000, 0), Thursday, Thursday)!;

        Assert.Equal(24 * 1_000_000_000_000L, quote.CostPicos);
    }

    [Fact]
    public void Haiku_s_long_prompts_cost_the_higher_rates_for_every_token()
    {
        ModelPrice haiku = Price("anthropic", "claude-haiku-5-5");

        Assert.Equal(100_000L * 100_000, haiku.Quote(UsageTokens.Of(100_000, 0, 0, 0, 0, 0), Thursday, Thursday)!.CostPicos);
        Assert.Equal(100_001L * 500_000, haiku.Quote(UsageTokens.Of(100_001, 0, 0, 0, 0, 0), Thursday, Thursday)!.CostPicos);
    }

    [Fact]
    public void Gemini_3_8_Flash_costs_its_announced_new_price_from_the_first_of_January()
    {
        ModelPrice flash = Price("google", "gemini-3.8-flash");
        var january = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        UsageTokens million = UsageTokens.Of(1_000_000, 0, 0, 0, 0, 0);

        Assert.Equal((750_000_000_000L, 1_500_000_000_000L), (flash.Quote(million, Thursday, Thursday)!.CostPicos, flash.Quote(million, january, january)!.CostPicos));
    }

    [Fact]
    public void DeepSeek_is_half_price_off_peak_and_at_most_the_peak_price_in_a_peak_hour()
    {
        ModelPrice flash = Price("deepseek", "deepseek-flash");
        UsageTokens tokens = UsageTokens.Of(1_000_000, 0, 0, 0, 0, 0);
        var peak = new DateTimeOffset(2026, 12, 3, 8, 0, 0, TimeSpan.Zero);

        Assert.Equal((150_000_000_000L, false), (flash.Quote(tokens, Thursday, Thursday)!.CostPicos, flash.Quote(tokens, Thursday, Thursday)!.AtMost));
        Assert.Equal((300_000_000_000L, true), (flash.Quote(tokens, peak, peak)!.CostPicos, flash.Quote(tokens, peak, peak)!.AtMost));
    }

    [Fact]
    public void A_GPT_5_6_request_above_272K_that_writes_to_the_cache_has_no_known_cost()
    {
        ModelPrice sol = Price("openai", "gpt-5.6-sol");

        Assert.Null(sol.Quote(UsageTokens.Of(300_000, 0, 10_000, 0, 100, 0), Thursday, Thursday));
        Assert.NotNull(sol.Quote(UsageTokens.Of(300_000, 100_000, 0, 0, 100, 0), Thursday, Thursday));
    }

    [Fact]
    public void A_model_without_a_shipped_price_has_none_and_a_free_one_costs_nothing()
    {
        Assert.Null(CatalogPrices.Of(null));
        Assert.Same(ModelPrice.Nothing, CatalogPrices.Of(new CatalogPricing(Free: true)));
        Assert.Null(CatalogPrices.Of(new CatalogPricing(Input: 1m, Output: 2m)));
    }

    private static ModelPrice Price(string provider, string model)
    {
        CatalogModel found = Shipped.Find(provider)!.Models!.Single(one => string.Equals(one.Id, model, StringComparison.Ordinal));
        return CatalogPrices.Of(found.Pricing, found.PricingLater)!;
    }
}
