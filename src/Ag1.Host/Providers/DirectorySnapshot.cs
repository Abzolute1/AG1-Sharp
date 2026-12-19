using Ag1.Domain.Providers;

namespace Ag1.Host.Providers;

/// <summary>
/// The providers and their models as the Host knows them at one moment (provider setup of 2026-12-03): every provider of the catalog,
/// connected or not, then every server found on this PC, each with its merged models.
/// </summary>
/// <param name="Providers">The providers, in the Settings page's order.</param>
internal sealed record DirectorySnapshot(IReadOnlyList<ProviderView> Providers)
{
    /// <summary>A snapshot with nothing in it.</summary>
    public static DirectorySnapshot Empty { get; } = new([]);

    /// <summary>Every model of every provider.</summary>
    public IEnumerable<DirectoryModel> Models => Providers.SelectMany(static provider => provider.Models);

    /// <summary>
    /// The model <paramref name="profile"/> reaches: the one of the same origin and model; for a server on this PC that serves one model
    /// at a time, the one it serves, whatever the profile calls it. Null for a model the directory does not know.
    /// </summary>
    public DirectoryModel? Find(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return Models.FirstOrDefault(model => model.Profile is { } own && string.Equals(CustomServers.Root(own.BaseUrl), CustomServers.Root(profile.BaseUrl), StringComparison.Ordinal) && string.Equals(own.Model, profile.Model, StringComparison.Ordinal))
            ?? (profile.Local ? Providers.FirstOrDefault(provider => provider.PerServer && string.Equals(provider.Origin, profile.Origin, StringComparison.Ordinal))?.Models is [var first, ..] ? first : null : null);
    }

    /// <summary>The provider <paramref name="id"/> names, or null.</summary>
    public ProviderView? Provider(string id) => Providers.FirstOrDefault(provider => string.Equals(provider.Id, id, StringComparison.Ordinal));

    /// <summary>
    /// The models new sessions take when the owner chose none, best first (the default rule): each connected provider's preferred model,
    /// in the catalog's order, as its file names it; then each model of each server found on this PC; then every other available one.
    /// </summary>
    public IReadOnlyList<DirectoryModel> Preferred()
    {
        var order = new List<DirectoryModel>();
        order.AddRange(Providers.Where(static provider => !string.Equals(provider.Kind, Contracts.Ipc.ProviderWords.Local, StringComparison.Ordinal))
            .Select(provider => provider.Models.FirstOrDefault(model => model.Available && string.Equals(model.Facts.Model, provider.PreferredModel, StringComparison.Ordinal)))
            .OfType<DirectoryModel>());
        order.AddRange(Providers.Where(static provider => string.Equals(provider.Kind, Contracts.Ipc.ProviderWords.Local, StringComparison.Ordinal)).SelectMany(static provider => provider.Models).Where(static model => model.Available));
        order.AddRange(Models.Where(static model => model.Available));
        return [.. order.Distinct()];
    }
}
