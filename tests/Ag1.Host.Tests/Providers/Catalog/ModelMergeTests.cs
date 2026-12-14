using Ag1.Contracts.Ipc;
using Ag1.Domain.Providers;
using Ag1.Host.Providers;
using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Tests.Providers.Catalog;

/// <summary>
/// The merge rule (provider setup of 2026-12-03): the provider's own list decides which models a key unlocks; the catalog gives their
/// reasoning; levels and prices the provider reports win; a model the catalog does not know runs at its own default with no reasoning
/// member; a price nobody stated stays unknown all the way to the client; a model on this PC is free.
/// </summary>
public sealed class ModelMergeTests
{
    private static ShippedCatalog Shipped => ShippedCatalog.Shipped;

    private static CatalogFile Anthropic => Shipped.Find("anthropic")!;

    [Fact]
    public void A_whole_list_decides_which_models_exist_and_the_catalog_gives_their_reasoning()
    {
        ListedModel opus = new("claude-opus-5-5", "Claude Opus 5.5", 1_000_000, 128_000);
        ListedModel other = new("claude-next-1", "Claude Next");

        IReadOnlyList<ModelFacts> merged = ModelMerge.Merge(Shipped, Anthropic, [other, opus], complete: true);

        Assert.Equal(["claude-opus-5-5", "claude-next-1"], merged.Select(static facts => facts.Model), StringComparer.Ordinal);
        ModelFacts known = merged[0];
        Assert.Equal(("output_config.effort", "medium", true), (known.Wire.EffortPath, known.Default, known.Controllable));
        Assert.Equal(["low", "medium", "high", "xhigh", "max"], known.Choosable);
        ModelFacts unknown = merged[1];
        Assert.Equal(ReasoningWire.Silent, unknown.Wire);
        Assert.Equal((ProviderWords.NoReasoning, false, false, "Claude Next"), (unknown.Kind, unknown.Controllable, unknown.Known, unknown.DisplayName));
        Assert.Empty(unknown.Choosable);
    }

    [Fact]
    public void A_list_that_is_one_page_of_more_keeps_the_catalog_s_models_it_did_not_reach()
    {
        IReadOnlyList<ModelFacts> merged = ModelMerge.Merge(Shipped, Anthropic, [new ListedModel("claude-opus-5-5")], complete: false);
        IReadOnlyList<ModelFacts> none = ModelMerge.Merge(Shipped, Anthropic, null, complete: false);

        Assert.Equal(Anthropic.Models!.Select(static model => model.Id), merged.Select(static facts => facts.Model), StringComparer.Ordinal);
        Assert.Equal(["claude-fable-5-2", "claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5"], merged.Take(4).Select(static facts => facts.Model), StringComparer.Ordinal);
        Assert.Equal(merged.Select(static facts => facts.Model), none.Select(static facts => facts.Model), StringComparer.Ordinal);
    }

    [Fact]
    public void Levels_the_provider_reports_win_over_the_catalog_s()
    {
        // Not every model that has max has xhigh (the research): the run-time capabilities decide.
        byte[] body = """
            {"data":[{"id":"claude-opus-5-5","display_name":"Claude Opus 5.5","max_input_tokens":900000,"max_tokens":64000,
              "capabilities":{"effort":{"supported":true,"low":{"supported":true},"medium":{"supported":true},"high":{"supported":true},"xhigh":{"supported":false},"max":{"supported":true}}}}],
             "has_more":false}
            """u8.ToArray();

        (IReadOnlyList<ListedModel> listed, bool complete) = ListingReader.Read(body, Anthropic.Provider.Listing!, null)!.Value;
        ModelFacts opus = ModelMerge.Merge(Shipped, Anthropic, listed, complete).Single();

        Assert.True(complete);
        Assert.Equal(["low", "medium", "high", "max"], opus.Levels.Select(static level => level.Value), StringComparer.Ordinal);
        Assert.Equal(["low", "medium", "high", "max"], opus.Wire.Levels);
        Assert.Equal((900_000, 64_000, "medium"), (opus.ContextWindow, opus.MaxOutputTokens, opus.Default));
        Assert.Equal("Extra high", Shipped.LabelOf("xhigh"));
    }

    [Fact]
    public void An_untrusted_list_is_cleaned_and_bounded()
    {
        byte[] body = """
            {"data":[{"id":"has space"},{"id":""},{"id":7},{"id":"fine-1","display_name":"A\u0007name\n\nwith\tcontrols that goes on and on and on and on and on and on and on and on and on and on and on and on"},
              {"id":"fine-1"}],"has_more":true}
            """u8.ToArray();

        (IReadOnlyList<ListedModel> listed, bool complete) = ListingReader.Read(body, Anthropic.Provider.Listing!, null)!.Value;

        ListedModel only = Assert.Single(listed);
        Assert.False(complete);
        Assert.Equal("fine-1", only.Id);
        Assert.StartsWith("A name with controls", only.DisplayName, StringComparison.Ordinal);
        Assert.True(only.DisplayName!.Length <= ListingReader.MaxName);
        Assert.Null(ListingReader.Read("not json"u8, Anthropic.Provider.Listing!, null));
        Assert.Null(ListingReader.Read("""{"models":[]}"""u8, Anthropic.Provider.Listing!, null));
    }

    [Fact]
    public void A_price_nobody_stated_stays_unknown_through_the_merge_and_the_list()
    {
        // The shipped catalog prices Opus 5.5 since the cost meter of 2026-12-03; a catalog entry without a price stands for one no page stated.
        CatalogFile unpriced = Anthropic with { Models = [Anthropic.Models!.Single(static model => string.Equals(model.Id, "claude-opus-5-5", StringComparison.Ordinal)) with { Pricing = null }] };
        ModelFacts opus = ModelMerge.Merge(Shipped, unpriced, [new ListedModel("claude-opus-5-5")], complete: true).Single();
        ModelInfoBody info = ModelInfos.Of(new DirectoryModel("anthropic", opus, null, Available: true, Shown: true, Tested: false));

        Assert.Null(opus.Pricing);
        Assert.Null(opus.Price);
        Assert.Null(info.Pricing);
        Assert.DoesNotContain("pricing", IpcBody.Encode(info).GetRawText(), StringComparison.Ordinal);
        CatalogPricing merged = ModelMerge.Prices(new CatalogPricing(Input: 3m, Currency: "USD", AsOf: "2026-12-03", Source: "https://example.test/prices"), new CatalogPricing(Output: 9m))!;
        Assert.Equal((3m, 9m, (decimal?)null), (merged.Input, merged.Output, merged.CacheRead));
    }

    [Fact]
    public void A_price_the_provider_lists_overrides_the_shipped_one_member_by_member()
    {
        var map = new CatalogPricingMap("pricing.prompt", "pricing.completion", "pricing.input_cache_read", null, null, "USD", PerTokens: 1m);
        CatalogFile file = Anthropic with { Models = [Anthropic.Models![1] with { Pricing = new CatalogPricing(Input: 4m, Output: 20m, CacheWrite5m: 5m, Currency: "USD", AsOf: "2026-12-03", Source: "https://example.test/prices") }] };
        byte[] body = """{"data":[{"id":"claude-opus-5-5","pricing":{"prompt":"0.000003","completion":0.000015}}]}"""u8.ToArray();

        (IReadOnlyList<ListedModel> listed, bool complete) = ListingReader.Read(body, file.Provider.Listing!, map)!.Value;
        CatalogPricing merged = ModelMerge.Merge(Shipped, file, listed, complete).Single().Pricing!;

        Assert.Equal((3m, 15m, (decimal?)null, 5m, "USD"), (merged.Input, merged.Output, merged.CacheRead, merged.CacheWrite5m, merged.Currency));
    }

    [Fact]
    public void A_model_on_this_PC_is_free_and_takes_the_levels_its_server_reports()
    {
        CatalogLocalServer llama = Shipped.Local.Servers[0];
        var server = new FoundServer(llama, "http://127.0.0.1:9931", 9931, [new FoundModel("local", "C:\\models\\Qwen 3.6.gguf", 65_536, ["none", "low", "medium", "high"])]);
        var store = new ProviderStateStore(Path.Combine(Path.GetTempPath(), "ag1s-merge-never-written"));

        DirectorySnapshot snapshot = DirectoryBuilder.Build(Shipped, store, new Dictionary<string, Ag1.Domain.Secrets.SecretStatus>(StringComparer.Ordinal), [server], Ag1.Host.Providers.HostProvider.BuiltIn);
        DirectoryModel model = snapshot.Provider("local-llamacpp-9931")!.Models.Single();
        ModelInfoBody info = ModelInfos.Of(model);

        Assert.Equal(true, info.Pricing?.Free);
        Assert.Null(info.Pricing!.Input);
        Assert.Equal(("local-llamacpp-9931", 65_536, true), (model.Profile!.Id, model.Profile.ContextWindow, model.Profile.Local));
        Assert.Equal(["none", "low", "medium", "high"], info.Reasoning.Levels.Select(static level => level.Value), StringComparer.Ordinal);
        // llama.cpp's none turns its thinking off, a real level a session may now choose (native adapters of 2026-12-03).
        Assert.Equal(["none", "low", "medium", "high"], model.Profile.Reasoning!.Levels);
        Assert.Equal("reasoning_effort", model.Profile.Reasoning.EffortPath);
    }
}
