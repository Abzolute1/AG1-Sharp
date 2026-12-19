namespace Ag1.Contracts.Ipc;

// The provider methods (provider setup of 2026-12-03). All four are owner only: an automation connection can neither set, check
// nor list keys. Only provider.key.set carries a key, from the owner's window to the Host, once; nothing the Host sends back ever
// does, nor anything derived from it but the vault's fingerprint.

/// <summary>
/// <c>provider.key.set</c>: the owner's key for a provider of the catalog. The Host checks it with the provider's free models
/// endpoint and stores it in the vault when the provider accepts it, or cannot be reached; the owner typing it into the owner's own
/// window is the authorisation, so nothing more is asked. The bytes are cleared by the Host once it is stored or refused.
/// </summary>
/// <param name="ProviderId">The catalog provider's id, such as <c>anthropic</c> or <c>deepseek</c>.</param>
/// <param name="KeyBase64">The key's UTF-8 bytes; base64 on the wire, as <c>keyBase64</c>. Empty only for an address that needs no key.</param>
/// <param name="BaseUrl">
/// For <c>openai-compatible</c> only, and required there: the address of the owner's OpenAI-compatible endpoint, such as
/// <c>https://llm.example.com/v1</c> or <c>http://192.168.1.20:8000/v1</c>; refused for any other provider.
/// </param>
public sealed record ProviderSetKeyBody(string ProviderId, ReadOnlyMemory<byte> KeyBase64, Uri? BaseUrl = null)
{
    /// <summary>Names the provider and nothing of the key.</summary>
    public override string ToString() => $"provider.key.set {ProviderId}";
}

/// <summary><c>provider.key.remove</c> and <c>provider.check</c>: which provider.</summary>
/// <param name="ProviderId">The catalog provider's id.</param>
public sealed record ProviderRefBody(string ProviderId);

/// <summary>The answer of <c>provider.list</c>: every provider of the catalog, then every model server found on this PC.</summary>
/// <param name="Providers">The providers, in the catalog's order, then the servers found.</param>
public sealed record ProviderListBody(IReadOnlyList<ProviderBody> Providers);

/// <summary>One provider as the Settings page shows it; the answer of <c>provider.key.set</c>, <c>provider.key.remove</c> and <c>provider.check</c>.</summary>
/// <param name="Id">Its id: a catalog provider's, or <c>local-</c> and the server's kind and port for one found on this PC.</param>
/// <param name="DisplayName">Its name.</param>
/// <param name="Kind">One of <see cref="ProviderWords.Cloud"/>, <see cref="ProviderWords.Local"/> ("on this PC") or <see cref="ProviderWords.Address"/>.</param>
/// <param name="Support">
/// How far this build can talk to it: <see cref="ProviderWords.Ready"/>, <see cref="ProviderWords.Limited"/> or
/// <see cref="ProviderWords.Planned"/>; its best model's state.
/// </param>
/// <param name="NeedsKey">Whether it takes a key.</param>
/// <param name="Connected">Whether it can be used now: a key is stored, or the server answered.</param>
/// <param name="Tested">Whether a real turn has completed with it on this PC; until then it is untested.</param>
/// <param name="Origin">Where requests go, scheme, host and port; empty for an address not given yet.</param>
/// <param name="Models">Its models: the ones its key unlocks once its list was read, else the catalog's.</param>
/// <param name="SupportNote">What <paramref name="Support"/> means for it, in a sentence; null for ready.</param>
/// <param name="Fingerprint8">The vault's fingerprint of the key stored; null when none is.</param>
/// <param name="KeySavedAt">When the key was saved through <c>provider.key.set</c>; null when none was, or it was stored another way.</param>
/// <param name="CheckedAt">When the key or server was last checked; null before the first check.</param>
/// <param name="Check">The last check's outcome: one of <see cref="ProviderWords.CheckOk"/>, <see cref="ProviderWords.CheckRefused"/>, <see cref="ProviderWords.CheckUnreachable"/> and <see cref="ProviderWords.CheckFailed"/>; null before the first.</param>
/// <param name="CheckWords">The provider's own words about a failed check, cleaned and cut short; null otherwise. Shown, never trusted.</param>
/// <param name="ModelsFetchedAt">When its list of models was last read from it; null when the shipped catalog's list is shown.</param>
/// <param name="ServerUrl">Full API root of a connected custom server. Used to identify an existing address before updating its key.</param>
public sealed record ProviderBody(
    string Id,
    string DisplayName,
    string Kind,
    string Support,
    bool NeedsKey,
    bool Connected,
    bool Tested,
    string Origin,
    IReadOnlyList<ModelInfoBody> Models,
    string? SupportNote = null,
    string? Fingerprint8 = null,
    DateTimeOffset? KeySavedAt = null,
    DateTimeOffset? CheckedAt = null,
    string? Check = null,
    string? CheckWords = null,
    DateTimeOffset? ModelsFetchedAt = null,
    Uri? ServerUrl = null);

/// <summary><c>model.show</c>, owner only: whether a model is offered in the model picker. Answered with the <see cref="ModelListBody"/> of new sessions.</summary>
/// <param name="Id">The model's id, as <see cref="ModelInfoBody.Id"/> gives it.</param>
/// <param name="Shown">Whether the picker offers it.</param>
public sealed record ModelShowBody(string Id, bool Shown);
