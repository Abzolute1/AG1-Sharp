namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The seam between the Models section and the Host's providers (v11, stage D). The Host's methods for it are being built by owner
/// decision (<c>provider.list</c>, <c>provider.setKey</c>, <c>provider.removeKey</c>, <c>provider.check</c>, <c>model.show</c>); the section is
/// built against this interface, driven by a fake in its tests, and wired to whatever of it the Host has. <see cref="Abilities"/> says
/// which operations exist, so the section never offers one that would do nothing, and says so where one is missing.
/// </summary>
public interface IProviderDirectory
{
    /// <summary>What this Host can do with providers.</summary>
    ProviderAbilities Abilities { get; }

    /// <summary>Whether this window may add or remove a key: an owner's.</summary>
    bool CanChange { get; }

    /// <summary>Every provider, connected or not, with its support state and its models.</summary>
    Task<IReadOnlyList<ProviderInfo>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Sends <paramref name="key"/> once as <paramref name="providerId"/>'s key. The caller lets go of the key as soon as this returns; the
    /// answer is the Host's result or the provider's own words, never the key.
    /// </summary>
    Task<ProviderAnswer> SetKeyAsync(string providerId, string key, CancellationToken cancellationToken);

    /// <summary>Removes <paramref name="providerId"/>'s key.</summary>
    Task<ProviderAnswer> RemoveKeyAsync(string providerId, CancellationToken cancellationToken);

    /// <summary>Checks <paramref name="providerId"/>'s key with the provider again.</summary>
    Task<ProviderAnswer> CheckAsync(string providerId, CancellationToken cancellationToken);

    /// <summary>
    /// Sets up the owner's own OpenAI-compatible server at <paramref name="address"/>, with <paramref name="key"/> when it takes one
    /// (empty when not). The caller lets go of the key as soon as this returns. A directory without the provider setup cannot.
    /// </summary>
    Task<ProviderAnswer> SetAddressAsync(Uri address, string key, string? existing, CancellationToken cancellationToken) =>
        Task.FromResult(new ProviderAnswer(false, "This version of the background service cannot add an address yet."));
}
