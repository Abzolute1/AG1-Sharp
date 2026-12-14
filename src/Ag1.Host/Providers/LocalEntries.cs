using Ag1.Contracts.Ipc;
using Ag1.Domain.Providers;
using Ag1.Host.LocalModels;
using Ag1.Host.LocalModels.Settings;
using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Providers;

/// <summary>
/// The model the built-in local profile reaches (2026-12-03): the one its server serves, named as a person reads it when it is the
/// library's; or, while no server answers, the library's model the desktop would start, which a session can use now (the desktop starts
/// the server from its saved settings when it is chosen or a message is sent). Only the profile at the address the harness starts its
/// server on (<c>127.0.0.1</c> at <see cref="LlamaArguments.DefaultPort"/>) is one the library's model can stand in for.
/// </summary>
internal static class LocalEntries
{
    /// <summary>The address the harness starts its local server on.</summary>
    public static readonly string Origin = "http://127.0.0.1:" + LlamaArguments.DefaultPort.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Whether <paramref name="profile"/> reaches the server the harness starts.</summary>
    public static bool IsStarted(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Local && string.Equals(profile.Origin, Origin, StringComparison.Ordinal);
    }

    /// <summary>
    /// The model <paramref name="profile"/> reaches: <paramref name="found"/>, named by the library when it serves the library's model,
    /// else the model <paramref name="startable"/> would start; null when neither.
    /// </summary>
    public static DirectoryModel? Model(ProviderProfile profile, DirectoryModel? found, LocalStartable? startable)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (found is not null)
        {
            // The library's model, served: named as a person reads it, and taking images when its projector was started with it.
            return startable is not null && string.Equals(found.Facts.DisplayName, startable.Alias, StringComparison.OrdinalIgnoreCase)
                ? found with { Facts = found.Facts with { DisplayName = startable.Name, Vision = startable.Vision ? true : found.Facts.Vision } }
                : found;
        }

        if (startable is null)
        {
            return null;
        }

        int? window = startable.ContextLength is { } tokens && tokens >= ProviderProfile.MinContextWindow ? Math.Min(tokens, ProviderProfile.MaxContextWindow) : null;
        var facts = new ModelFacts(
            ProfileIds.ForServer("llamacpp", LlamaArguments.DefaultPort), startable.Alias, startable.Name, window, null, null, startable.Vision ? true : null,
            ProviderWords.NoReasoning, [], null, null, false, null, ReasoningWire.Silent, ProviderWords.Ready, null, ShownByDefault: true,
            new CatalogPricing(Free: true), Known: false, Ag1.Domain.Providers.Pricing.ModelPrice.Nothing);
        return new DirectoryModel(profile.Id, facts, profile, Available: true, Shown: true, Tested: false);
    }

    /// <summary>The variant a person sees muted after a local model's name: how its weights are stored; null for any other model.</summary>
    public static string? VariantOf(ProviderProfile profile, LocalStartable? startable, DirectoryModel? model) =>
        IsStarted(profile) && startable is not null && model is not null && string.Equals(model.Facts.DisplayName, startable.Name, StringComparison.Ordinal) ? startable.Quantisation : null;
}
