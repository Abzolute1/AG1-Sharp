using System.Text;
using Ag1.Contracts.Model;
using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Tests.Providers.Catalog;

/// <summary>
/// The shipped catalog (provider setup of 2026-12-03): it loads and keeps its rules; every level a model defaults to is one of its
/// levels and every level the build sends is a word a session can choose; support is decided from the research's facts (OpenAI's
/// GPT-6.x and every Gemini model need an adapter not built yet); no price is filled in without a source; no model id is in code; and a
/// file that breaks a rule is refused with its file and model named.
/// </summary>
public sealed class ShippedCatalogTests
{
    private static ShippedCatalog Shipped => ShippedCatalog.Shipped;

    [Fact]
    public void The_catalog_loads_with_every_provider_the_owner_named_in_the_settings_order()
    {
        Assert.Equal(
            ["anthropic", "openai", "google", "xai", "deepseek", "mistral", "moonshot", "openrouter", "openai-compatible"],
            Shipped.Files.Select(static file => file.Provider.Id), StringComparer.Ordinal);
        Assert.Equal(["llamacpp", "ollama", "lmstudio", "vllm"], Shipped.Local.Servers.Select(static server => server.Kind), StringComparer.Ordinal);
        Assert.Equal([8080, 9931], Shipped.Local.Servers[0].Ports);
        Assert.Equal([11434], Shipped.Local.Servers[1].Ports);
        Assert.Equal([1234], Shipped.Local.Servers[2].Ports);
        Assert.Equal([8000], Shipped.Local.Servers[3].Ports);
    }

    [Fact]
    public void Every_shipped_level_and_default_is_consistent_and_every_level_sent_is_a_session_s_word()
    {
        foreach (CatalogFile file in Shipped.Files)
        {
            foreach (CatalogModel model in file.Models ?? [])
            {
                IReadOnlyList<CatalogLevel> levels = model.Reasoning.Levels ?? [];
                Assert.Equal(levels.Count, levels.Select(static level => level.Value).Distinct(StringComparer.Ordinal).Count());
                Assert.True(model.Reasoning.Default is null || levels.Any(level => string.Equals(level.Value, model.Reasoning.Default, StringComparison.Ordinal)), $"{model.Id}: its default is one of its levels");
                Assert.All(levels, static level => Assert.False(string.IsNullOrWhiteSpace(level.Label)));
                if (CatalogCheck.Controllable(file.Provider, model))
                {
                    Assert.All(levels, level => Assert.True(ModelEffortWords.TryParse(level.Value, out _), $"{model.Id}: {level.Value} is a session's word"));
                }
            }
        }
    }

    [Fact]
    public void Support_is_decided_from_the_research_s_facts()
    {
        Dictionary<string, string> support = Shipped.Files.SelectMany(static file => (file.Models ?? []).Select(model => (Key: file.Provider.Id + "/" + model.Id, model.Support))).ToDictionary(static pair => pair.Key, static pair => pair.Support, StringComparer.Ordinal);

        Assert.All(["claude-fable-5-2", "claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5"], id => Assert.Equal("ready", support["anthropic/" + id]));
        // OpenAI and Gemini on their native adapters (2026-12-03): every model ready, never live-verified.
        Assert.All(Shipped.Find("openai")!.Models!, static model => Assert.Equal("ready", model.Support));
        Assert.All(Shipped.Find("google")!.Models!, static model => Assert.Equal("ready", model.Support));
        Assert.Equal(("responses", "gemini"), (Shipped.Find("openai")!.Provider.Wire, Shipped.Find("google")!.Provider.Wire));
        Assert.All(["openai", "google"], id => Assert.Contains("Never live-verified", Shipped.Find(id)!.Provider.Note, StringComparison.Ordinal));
        Assert.All(["deepseek-flash", "deepseek-v4-pro"], id => Assert.Equal("ready", support["deepseek/" + id]));
        Assert.All(["grok-4.7", "grok-4.6", "grok-4.5", "grok-4.3"], id => Assert.Equal("limited", support["xai/" + id]));
        Assert.Equal(("limited", "limited"), (support["mistral/mistral-large-4-0"], support["moonshot/kimi-k3.1-pro"]));
    }

    [Fact]
    public void Only_levels_with_a_recorded_member_on_a_built_wire_are_controllable()
    {
        string[] controllable = [.. Shipped.Files.SelectMany(static file => (file.Models ?? []).Where(model => CatalogCheck.Controllable(file.Provider, model)).Select(model => file.Provider.Id + "/" + model.Id))];

        Assert.Equal(
            [
                "anthropic/claude-fable-5-2", "anthropic/claude-opus-5-5", "anthropic/claude-sonnet-5-5", "anthropic/claude-haiku-5-5",
                .. Shipped.Find("openai")!.Models!.Select(static model => "openai/" + model.Id),
                .. Shipped.Find("google")!.Models!.Select(static model => "google/" + model.Id),
                "deepseek/deepseek-flash", "deepseek/deepseek-v4-pro",
            ],
            controllable);
        Assert.Equal(["none", "low", "medium", "high", "xhigh", "max"], Shipped.Find("openai")!.Models!.Single(static model => string.Equals(model.Id, "gpt-6.1-terra", StringComparison.Ordinal)).Reasoning.Levels!.Select(static level => level.Value), StringComparer.Ordinal);
        Assert.Equal(["minimal", "low", "medium", "high"], Shipped.Find("google")!.Models!.Single(static model => string.Equals(model.Id, "gemini-3.6-flash", StringComparison.Ordinal)).Reasoning.Levels!.Select(static level => level.Value), StringComparer.Ordinal);
        CatalogModel deepseek = Shipped.Find("deepseek")!.Models![1];
        Assert.Equal(("chat", "reasoning_effort", "reasoningContentWithTools"), (deepseek.Reasoning.Request!.Wire, deepseek.Reasoning.Request.Effort, deepseek.Reasoning.Continuity!.Replay));
        Assert.Equal("output_config.effort", Shipped.Find("anthropic")!.Models![0].Reasoning.Request!.Effort);
    }

    [Fact]
    public void Every_price_names_the_provider_s_page_and_the_day_it_was_read_and_every_shown_major_model_has_one()
    {
        // The cost meter of 2026-12-03: each price was read on the provider's own page that day.
        Assert.All(Shipped.Files.SelectMany(static file => file.Models ?? []).Where(static model => model.Pricing is not null), static model =>
        {
            Assert.All((CatalogPricing[])[model.Pricing!, .. model.PricingLater ?? []], pricing => Assert.Equal(("USD", "2026-12-03", true), (pricing.Currency, pricing.AsOf, pricing.Source!.StartsWith("https://", StringComparison.Ordinal))));
            Assert.NotNull(CatalogPrices.Of(model.Pricing, model.PricingLater));
        });
        Assert.All(
            ((string[])["anthropic", "openai", "google", "xai", "deepseek"]).SelectMany(id => Shipped.Find(id)!.Models!.Where(static model => model.Shown).Select(model => (Id: id, Model: model))),
            static entry => Assert.True(entry.Model.Pricing is not null, $"{entry.Id}/{entry.Model.Id} has a price"));
        Assert.All(Shipped.Files, static file => Assert.Null(file.Provider.PricingFromModelsEndpoint));
        CatalogCaching anthropic = Shipped.Find("anthropic")!.Provider.Caching!;
        Assert.Equal((0.1m, 1.25m, 2m, 512), (anthropic.ReadMultiplier, anthropic.Write5mMultiplier, anthropic.Write1hMultiplier, anthropic.MinTokens));
        Assert.Equal(0.025m, Shipped.Find("anthropic")!.Models![0].Caching!.ReadMultiplier);
    }

    [Fact]
    public void No_model_id_of_the_catalog_is_written_in_the_provider_code()
    {
        string root = RepositoryRoot();
        string[] ids = [.. Shipped.Files.SelectMany(static file => file.Models ?? []).Select(static model => model.Id)];
        string[] sources = [.. ((string[])["src/Ag1.Host/Providers", "src/Ag1.Providers", "src/Ag1.Cli"]).SelectMany(folder => Directory.GetFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories))];

        Assert.NotEmpty(sources);
        foreach (string source in sources)
        {
            string text = File.ReadAllText(source, Encoding.UTF8);
            Assert.All(ids, id => Assert.False(text.Contains('"' + id + '"', StringComparison.Ordinal), $"{source} names the model {id} in code"));
        }
    }

    [Fact]
    public void A_file_that_breaks_a_rule_is_refused_with_its_provider_and_model_named()
    {
        CatalogFile deepseek = Shipped.Find("deepseek")!;
        CatalogModel model = deepseek.Models![0];
        (string Rule, CatalogFile File)[] broken =
        [
            ("its default level is one of its levels", deepseek with { Models = [model with { Reasoning = model.Reasoning with { Default = "medium" } }] }),
            ("is listed once", deepseek with { Models = [model, model] }),
            ($"a level sent on the wire is one of {string.Join(", ", ModelEffortWords.Every)}", deepseek with { Models = [model with { Reasoning = model.Reasoning with { Levels = [new CatalogLevel("ultra", "Ultra")], Default = null } }] }),
            ("thought signatures are replayed on the Gemini wire only", deepseek with { Models = [model with { Reasoning = model.Reasoning with { Continuity = new CatalogContinuity("thoughtSignatures") } }] }),
            ("its support is a support word, with a note unless ready", deepseek with { Models = [model with { Support = "limited", SupportNote = null }] }),
            ("its preferred model is one of its models that is not planned", deepseek with { Provider = deepseek.Provider with { PreferredModel = "deepseek-unknown" } }),
            ("a price states its currency, the date it was read and its source", deepseek with { Models = [model with { Pricing = new CatalogPricing(Input: 1m) }] }),
            ("A price per million tokens is 0 to a million, with at most six decimals", deepseek with { Models = [model with { Pricing = model.Pricing! with { Input = 0.0000001m } }] }),
            ("later prices follow a price of now", deepseek with { Models = [model with { Pricing = null, PricingLater = [model.Pricing!] }] }),
        ];

        foreach ((string rule, CatalogFile file) in broken)
        {
            InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => new ShippedCatalog([.. Shipped.Files.Where(static one => !string.Equals(one.Provider.Id, "deepseek", StringComparison.Ordinal) && !string.Equals(one.Provider.Id, "google", StringComparison.Ordinal)), file], Shipped.Local));
            Assert.Contains(rule, refused.Message, StringComparison.Ordinal);
            Assert.Contains(file.Provider.Id, refused.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_misspelt_member_is_named_rather_than_ignored()
    {
        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => ShippedCatalog.ReadFile(
            """{ "version": 1, "provider": { "id": "x", "displayName": "X", "kind": "cloud", "baseUrl": "https://x.example", "wire": "chat", "chatPath": "/chat/completions", "auth": { "header": "authorization", "prefix": "Bearer " }, "unlistedSupport": "ready", "showUnlisted": false, "prefferedModel": null } }"""u8,
            "x.json"));

        Assert.Contains("x.json", refused.Message, StringComparison.Ordinal);
        Assert.Contains("prefferedModel", refused.Message, StringComparison.Ordinal);
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? at = new(AppContext.BaseDirectory);
        while (at is not null && !File.Exists(Path.Combine(at.FullName, "Ag1.slnx")))
        {
            at = at.Parent;
        }

        return at?.FullName ?? throw new InvalidOperationException("The repository's root was not found above the tests.");
    }
}
