namespace Ag1.Host.Providers;

/// <summary>
/// What the Host keeps about one provider in <c>provider-state.json</c> (provider setup of 2026-12-03). Never a key, nor anything
/// derived from one: the vault keeps the key and its fingerprint.
/// </summary>
/// <param name="KeySavedAt">When the owner saved its key through <c>provider.key.set</c>.</param>
/// <param name="CheckedAt">When its key or address was last checked.</param>
/// <param name="Check">The outcome of that check, a <see cref="Contracts.Ipc.ProviderWords"/> check word.</param>
/// <param name="CheckWords">The provider's own words about a failed check, cleaned and cut.</param>
/// <param name="TestedAt">When a real turn first completed with it on this PC.</param>
/// <param name="BaseUrl">For an address: the URL the owner gave.</param>
/// <param name="ModelsFetchedAt">When its list of models was last read.</param>
/// <param name="ModelsComplete">Whether that list was whole.</param>
/// <param name="Models">That list, cleaned.</param>
internal sealed record ProviderRecord(
    DateTimeOffset? KeySavedAt = null,
    DateTimeOffset? CheckedAt = null,
    string? Check = null,
    string? CheckWords = null,
    DateTimeOffset? TestedAt = null,
    string? BaseUrl = null,
    DateTimeOffset? ModelsFetchedAt = null,
    bool? ModelsComplete = null,
    IReadOnlyList<ListedModel>? Models = null);
