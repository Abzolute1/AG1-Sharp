using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Providers;

/// <summary>What the picker and the Settings page are told of a model (provider setup of 2026-12-03): <see cref="ModelInfoBody"/>.</summary>
internal static class ModelInfos
{
    /// <summary>The model of a directory, as the Settings page lists it under its provider.</summary>
    public static ModelInfoBody Of(DirectoryModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ModelFacts facts = model.Facts;
        return new ModelInfoBody(
            model.Id,
            facts.Model,
            CustomServers.Named(facts.ProviderId) && model.Profile is { } custom
                ? $"{facts.DisplayName} · {custom.BaseUrl.Authority} ({facts.ProviderId[^8..]})"
                : facts.DisplayName,
            facts.ProviderId,
            Reasoning(facts),
            facts.Support,
            model.Shown,
            model.Available,
            model.Tested,
            facts.ContextWindow,
            facts.SupportNote,
            Pricing(facts.Pricing),
            facts.Tools,
            facts.Vision);
    }

    /// <summary>A profile of the catalog view, as the picker shows it.</summary>
    public static ModelInfoBody Of(CatalogEntry entry, EntryFacts facts, IReadOnlyDictionary<string, bool> shown)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(facts);
        ProviderProfile profile = entry.Profile;
        if (facts.Wired && facts.Model is { } model)
        {
            return Of(model) with { Id = profile.Id, Available = facts.Available, Shown = shown.TryGetValue(profile.Id, out bool on) ? on : model.Shown, ContextWindow = profile.ContextWindow, Variant = facts.Variant };
        }

        // The owner's own profile, a test's, or a built-in one the catalog does not know: as the profile states it.
        bool anthropic = profile.Protocol == ProviderProtocol.Anthropic;
        ModelReasoningBody reasoning = !facts.Wired && anthropic
            ? new ModelReasoningBody(ProviderWords.Effort, [.. ModelEffortWords.All.Select(static word => new ModelLevelBody(word, ShippedCatalog.Shipped.LabelOf(word)))], Controllable: true, profile.Effort, Note: "Your profile: the levels are those the Anthropic wire takes.")
            : new ModelReasoningBody(ProviderWords.NoReasoning, [], Controllable: false);
        return new ModelInfoBody(
            profile.Id,
            profile.Model,
            facts.Model?.Facts.DisplayName ?? profile.Model,
            facts.Model?.Facts.ProviderId ?? (profile.SelfHosted ? ProviderWords.Local : "yours"),
            reasoning,
            ProviderWords.Ready,
            shown.TryGetValue(profile.Id, out bool shownByOwner) ? shownByOwner : true,
            facts.Available,
            facts.Model?.Tested ?? false,
            profile.ContextWindow,
            null,
            profile.SelfHosted ? new ModelPricingBody(Free: true) : null);
    }

    private static ModelReasoningBody Reasoning(ModelFacts facts) => new(
        facts.Kind,
        [.. facts.Levels.Select(static level => new ModelLevelBody(level.Value, level.Label))],
        facts.Controllable,
        facts.Default,
        facts.AlwaysOn,
        facts.ReasoningNote);

    /// <summary>The prices of a model as the contract carries them; null stays null, which is unknown.</summary>
    public static ModelPricingBody? Pricing(CatalogPricing? pricing) => pricing is null
        ? null
        : new ModelPricingBody(pricing.Input, pricing.Output, pricing.CacheRead, pricing.CacheWrite5m, pricing.CacheWrite1h, pricing.Currency, pricing.AsOf, pricing.Source, pricing.Free);
}
