namespace Ag1.Host.Providers;

/// <summary>The form of <c>provider-state.json</c>.</summary>
/// <param name="Version">The format's version: 1.</param>
/// <param name="Providers">Each provider's record, by its id.</param>
/// <param name="Shown">The owner's on/off of a model in the picker, by its id.</param>
internal sealed record ProviderStateFile(int Version, IReadOnlyDictionary<string, ProviderRecord>? Providers = null, IReadOnlyDictionary<string, bool>? Shown = null);
