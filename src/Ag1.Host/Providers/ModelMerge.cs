using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Providers;

/// <summary>
/// The merge rule of the research (provider setup of 2026-12-03; research notes, "Merge rule for
/// the picker"): the provider's models endpoint decides which models exist for a key; the shipped catalog supplies reasoning controls
/// and replay rules; levels and prices the provider reports at run time win; a model the catalog does not know gets the model's own
/// default only, and no reasoning member is sent for it.
/// </summary>
internal static class ModelMerge
{
    /// <summary>The order level words are shown in when a provider reports them in another.</summary>
    private static readonly string[] Ladder = ["none", "off", "minimal", "low", "medium", "high", "xhigh", "max"];

    /// <summary>
    /// The models of <paramref name="file"/>'s provider: with a <paramref name="listed"/> list, those it names (the catalog's first, in
    /// its order), and, when the list is not <paramref name="complete"/>, the catalog's it did not reach; without one, the catalog's.
    /// </summary>
    public static IReadOnlyList<ModelFacts> Merge(ShippedCatalog catalog, CatalogFile file, IReadOnlyList<ListedModel>? listed, bool complete)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(file);
        IReadOnlyList<CatalogModel> known = file.Models ?? [];
        if (listed is null)
        {
            return [.. known.Select(model => Facts(catalog, file.Provider, model, null))];
        }

        var byId = listed.ToDictionary(static model => model.Id, StringComparer.Ordinal);
        var merged = new List<ModelFacts>();
        foreach (CatalogModel model in known)
        {
            if (byId.TryGetValue(model.Id, out ListedModel? seen) || !complete)
            {
                merged.Add(Facts(catalog, file.Provider, model, seen));
            }
        }

        merged.AddRange(listed.Where(model => !known.Any(one => string.Equals(one.Id, model.Id, StringComparison.Ordinal))).Select(model => Unlisted(catalog, file.Provider, model)));
        return merged;
    }

    /// <summary>The facts of a model the catalog knows, with what its provider's list said of it.</summary>
    public static ModelFacts Facts(ShippedCatalog catalog, CatalogProvider provider, CatalogModel model, ListedModel? seen)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(model);
        CatalogReasoning reasoning = model.Reasoning;
        bool reported = seen?.Levels is not null;
        IReadOnlyList<CatalogLevel> levels = seen?.Levels is { } runtime ? Labelled(catalog, runtime, reasoning.Levels) : reasoning.Levels ?? [];
        string? fallback = reasoning.Default is { } shipped && levels.Any(level => string.Equals(level.Value, shipped, StringComparison.Ordinal)) ? shipped : seen?.DefaultLevel;
        bool controllable = CatalogCheck.Controllable(provider, model) && levels.Any(static level => ModelEffortWords.TryParse(level.Value, out _));
        ReasoningReplay replay = string.Equals(reasoning.Continuity?.Replay, "reasoningContentWithTools", StringComparison.Ordinal) ? ReasoningReplay.ReasoningContentWithTools : ReasoningReplay.None;
        ReasoningWire wire = controllable
            ? new ReasoningWire(reasoning.Request!.Effort, [.. levels.Select(static level => level.Value).Where(static value => ModelEffortWords.TryParse(value, out _))], replay)
            : new ReasoningWire(null, [], replay);
        string kind = string.Equals(reasoning.Kind, "unknown", StringComparison.Ordinal) ? (levels.Count > 0 ? ProviderWords.Effort : ProviderWords.NoReasoning) : reasoning.Kind;
        return new ModelFacts(
            provider.Id,
            model.Id,
            model.DisplayName,
            seen?.ContextWindow ?? model.ContextWindow,
            seen?.MaxOutputTokens ?? model.MaxOutputTokens,
            model.Tools,
            model.Vision,
            levels.Count == 0 ? ProviderWords.NoReasoning : kind,
            levels,
            fallback,
            reasoning.AlwaysOn,
            controllable,
            Note(provider, model, controllable, levels.Count > 0, reported),
            wire,
            model.Support,
            model.SupportNote,
            model.Shown,
            Prices(model.Pricing, seen?.Pricing),
            Known: true,
            CatalogPrices.Of(Prices(model.Pricing, seen?.Pricing), model.PricingLater));
    }

    /// <summary>The facts of a model its provider lists and the catalog does not know: its own default only.</summary>
    public static ModelFacts Unlisted(ShippedCatalog catalog, CatalogProvider provider, ListedModel seen)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(seen);
        IReadOnlyList<CatalogLevel> levels = seen.Levels is { } runtime ? Labelled(catalog, runtime, null) : [];
        return new ModelFacts(
            provider.Id,
            seen.Id,
            seen.DisplayName ?? seen.Id,
            seen.ContextWindow,
            seen.MaxOutputTokens,
            null,
            null,
            levels.Count > 0 ? ProviderWords.Effort : ProviderWords.NoReasoning,
            levels,
            seen.DefaultLevel,
            null,
            false,
            "Not in this build's catalog: no reasoning member is sent, and the model uses its own default.",
            ReasoningWire.Silent,
            provider.UnlistedSupport,
            provider.UnlistedNote,
            provider.ShowUnlisted,
            Prices(null, seen.Pricing),
            Known: false,
            CatalogPrices.Of(seen.Pricing));
    }

    /// <summary>Prices the provider listed over the shipped ones, member by member; null stays null, which is unknown.</summary>
    public static CatalogPricing? Prices(CatalogPricing? shipped, CatalogPricing? listed)
    {
        if (listed is null)
        {
            return shipped;
        }

        if (shipped is null)
        {
            return listed;
        }

        return shipped with
        {
            Input = listed.Input ?? shipped.Input,
            Output = listed.Output ?? shipped.Output,
            CacheRead = listed.CacheRead ?? shipped.CacheRead,
            CacheWrite5m = listed.CacheWrite5m ?? shipped.CacheWrite5m,
            CacheWrite1h = listed.CacheWrite1h ?? shipped.CacheWrite1h,
            Currency = listed.Currency ?? shipped.Currency,
            AsOf = listed.AsOf ?? shipped.AsOf,
            Source = listed.Source ?? shipped.Source,
        };
    }

    /// <summary>Level words with their labels, in the ladder's order where they are on it.</summary>
    public static IReadOnlyList<CatalogLevel> Labelled(ShippedCatalog catalog, IReadOnlyList<string> words, IReadOnlyList<CatalogLevel>? shipped)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(words);
        return [.. words
            .OrderBy(static word => Array.IndexOf(Ladder, word) is var rung and >= 0 ? rung : Ladder.Length)
            .Select(word => shipped?.FirstOrDefault(level => string.Equals(level.Value, word, StringComparison.Ordinal)) ?? new CatalogLevel(word, catalog.LabelOf(word)))];
    }

    private static string? Note(CatalogProvider provider, CatalogModel model, bool controllable, bool hasLevels, bool reported)
    {
        if (controllable)
        {
            return reported ? $"Levels as {provider.DisplayName} reports them for this key." : null;
        }

        if (!hasLevels)
        {
            return null;
        }

        return model.Reasoning.Request switch
        {
            null or { Effort: null } => "The member that sets a level was not recorded; the model uses its own default.",
            _ => "This build sends no level for it; the model uses its own default.",
        };
    }
}
