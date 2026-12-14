namespace Ag1.Host.Providers;

/// <summary>One provider in a <see cref="DirectorySnapshot"/>.</summary>
/// <param name="Id">Its id.</param>
/// <param name="DisplayName">Its name.</param>
/// <param name="Kind">A <see cref="Contracts.Ipc.ProviderWords"/> kind.</param>
/// <param name="Support">Its best model's support.</param>
/// <param name="SupportNote">What that means; null for ready.</param>
/// <param name="NeedsKey">Whether it takes a key.</param>
/// <param name="Connected">Whether it can be used now.</param>
/// <param name="Origin">Where its requests go; empty for an address not given yet.</param>
/// <param name="Record">What the Host keeps about it.</param>
/// <param name="Fingerprint">The vault's fingerprint of its key; null when none is stored.</param>
/// <param name="Models">Its models.</param>
/// <param name="PreferredModel">The model it gives new sessions when it is the first connected; null for none.</param>
/// <param name="PerServer">For a server on this PC: whether it serves one model at a time.</param>
internal sealed record ProviderView(
    string Id,
    string DisplayName,
    string Kind,
    string Support,
    string? SupportNote,
    bool NeedsKey,
    bool Connected,
    string Origin,
    ProviderRecord Record,
    string? Fingerprint,
    IReadOnlyList<DirectoryModel> Models,
    string? PreferredModel,
    bool PerServer = false);
