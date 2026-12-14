namespace Ag1.Contracts.Ipc;

/// <summary>
/// One model as the model picker and the Settings page show it (provider setup of 2026-12-03): what the provider's own list says
/// exists for the stored key, with the reasoning control the shipped catalog gives it, where the provider reports its levels at run
/// time those. No key's reference, value or presence is in it beyond <paramref name="Available"/>.
/// </summary>
/// <param name="Id">
/// The id <c>model.set</c> takes: the profile's id. A model of a provider not connected has the id it will have once it is.
/// </param>
/// <param name="Model">The model's id at the provider.</param>
/// <param name="DisplayName">Its name for a person.</param>
/// <param name="Provider">Its provider's id, as <see cref="ProviderBody.Id"/>.</param>
/// <param name="Reasoning">Its reasoning control: kind, the exact levels with their labels, and the default.</param>
/// <param name="Support">One of <see cref="ProviderWords.Ready"/>, <see cref="ProviderWords.Limited"/> and <see cref="ProviderWords.Planned"/>.</param>
/// <param name="Shown">Whether the picker offers it: the owner's choice with <c>model.show</c>, else the catalog's.</param>
/// <param name="Available">Whether a session can use it now: its provider is connected and its support is not planned.</param>
/// <param name="Tested">Whether a real turn has completed with its provider on this PC.</param>
/// <param name="ContextWindow">Its context window in tokens; null when unknown.</param>
/// <param name="SupportNote">What <paramref name="Support"/> means for it; null for ready.</param>
/// <param name="Pricing">What it costs per million tokens, as shipped or as the provider lists it; null, and every null price in it, means unknown, never free.</param>
/// <param name="Tools">Whether it takes tools; null when unknown.</param>
/// <param name="Vision">Whether it takes images; null when unknown.</param>
/// <param name="Ultra">
/// True when a session of it may run its turns as Ultra orchestrations (parallel subagents of 2026-12-03): a cloud model that takes
/// tools and has the extra high reasoning level. Absent otherwise, and the menu then shows no Ultra switch for it.
/// </param>
/// <param name="Variant">
/// For a model on this PC: how its weights are stored, such as <c>Q4_K_XL</c>, shown muted after its name (2026-12-03); absent otherwise.
/// </param>
public sealed record ModelInfoBody(
    string Id,
    string Model,
    string DisplayName,
    string Provider,
    ModelReasoningBody Reasoning,
    string Support,
    bool Shown,
    bool Available,
    bool Tested,
    int? ContextWindow = null,
    string? SupportNote = null,
    ModelPricingBody? Pricing = null,
    bool? Tools = null,
    bool? Vision = null,
    bool? Ultra = null,
    string? Variant = null);

/// <summary>A model's reasoning control.</summary>
/// <param name="Kind">One of <see cref="ProviderWords.Effort"/>, <see cref="ProviderWords.ToggleEffort"/>, <see cref="ProviderWords.Level"/> and <see cref="ProviderWords.NoReasoning"/>.</param>
/// <param name="Levels">Every level the model has, lowest first; empty for none.</param>
/// <param name="Controllable">
/// Whether this build sends a level on the wire it uses for the model; when false the levels are shown for what they are and a
/// session takes the model's own default.
/// </param>
/// <param name="Default">The level the model uses when none is sent; null when unknown.</param>
/// <param name="AlwaysOn">Whether its reasoning cannot be turned off; null when unknown.</param>
/// <param name="Note">Why the levels are not controllable, or what limits them; null when nothing does.</param>
public sealed record ModelReasoningBody(string Kind, IReadOnlyList<ModelLevelBody> Levels, bool Controllable, string? Default = null, bool? AlwaysOn = null, string? Note = null);

/// <summary>One reasoning level.</summary>
/// <param name="Value">The word <c>model.set</c> takes and the wire carries, such as <c>xhigh</c>.</param>
/// <param name="Label">Its label for a person, such as <c>Extra high</c>.</param>
public sealed record ModelLevelBody(string Value, string Label);

/// <summary>
/// A model's prices per million tokens, for a cost meter. Every price is nullable, and null means the price is unknown: a client
/// shows "cost unknown", never zero.
/// </summary>
/// <param name="Input">Input tokens.</param>
/// <param name="Output">Output tokens.</param>
/// <param name="CacheRead">Input tokens read from the prompt cache.</param>
/// <param name="CacheWrite5m">Input tokens written to a five-minute cache.</param>
/// <param name="CacheWrite1h">Input tokens written to a one-hour cache.</param>
/// <param name="Currency">The ISO 4217 code of the prices.</param>
/// <param name="AsOf">The date the prices were read, as <c>yyyy-MM-dd</c>.</param>
/// <param name="Source">Where they were read.</param>
/// <param name="Free">True for a model that costs nothing, a model on this PC; null otherwise.</param>
public sealed record ModelPricingBody(
    decimal? Input = null,
    decimal? Output = null,
    decimal? CacheRead = null,
    decimal? CacheWrite5m = null,
    decimal? CacheWrite1h = null,
    string? Currency = null,
    string? AsOf = null,
    string? Source = null,
    bool? Free = null);
