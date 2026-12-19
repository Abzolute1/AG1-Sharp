namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The scripted providers of Settings-v11: Anthropic connected with its models, the other main providers without a key, the catalog's
/// others under "Another provider". A key is never kept: any key of at least the minimum length is accepted as a provider would, one
/// starting with <c>bad</c> is refused in the provider's own words, so both answers can be seen. It holds no key after a call.
/// </summary>
public sealed class SampleProviderDirectory : IProviderDirectory
{
    private readonly HashSet<string> _connected = new(StringComparer.Ordinal) { "anthropic" };

    /// <inheritdoc />
    public ProviderAbilities Abilities { get; } = new(ListsProviders: true, ChecksKeys: true, AsksToKeep: false, Checks: true);

    /// <inheritdoc />
    public bool CanChange => true;

    /// <inheritdoc />
    public Task<IReadOnlyList<ProviderInfo>> ListAsync(CancellationToken cancellationToken)
    {
        (string Id, string Name, string[] Models)[] catalog =
        [
            ("anthropic", "Anthropic", ["Fable 5.2", "Opus 5.5", "Sonnet 5.5", "Haiku 5.5"]),
            ("openai", "OpenAI", []),
            ("google", "Google", []),
            ("xai", "xAI", []),
            ("deepseek", "DeepSeek", []),
            ("mistral", "Mistral", []),
            ("moonshot", "Moonshot", []),
            ("openrouter", "OpenRouter", []),
        ];
        IReadOnlyList<ProviderInfo> listed =
        [
            .. catalog.Select(provider => new ProviderInfo(provider.Id, provider.Name, ProviderSupport.Ready, _connected.Contains(provider.Id), _connected.Contains(provider.Id) ? provider.Models : [], Tested: true)),
            new ProviderInfo(ProviderFacts.Address, "Your address", ProviderSupport.Ready, Connected: false, []) { NeedsAddress = true },
        ];
        return Task.FromResult(listed);
    }

    /// <inheritdoc />
    public Task<ProviderAnswer> SetKeyAsync(string providerId, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.StartsWith("bad", StringComparison.Ordinal))
        {
            return Task.FromResult(new ProviderAnswer(false, "the provider said this key is not valid. Copy it again from its key page"));
        }

        _ = _connected.Add(providerId);
        return Task.FromResult(ProviderAnswer.Done);
    }

    /// <inheritdoc />
    public Task<ProviderAnswer> RemoveKeyAsync(string providerId, CancellationToken cancellationToken)
    {
        _ = _connected.Remove(providerId);
        return Task.FromResult(ProviderAnswer.Done);
    }

    /// <inheritdoc />
    public Task<ProviderAnswer> CheckAsync(string providerId, CancellationToken cancellationToken) => Task.FromResult(new ProviderAnswer(true, "Checked just now: the key works."));

    /// <inheritdoc />
    public Task<ProviderAnswer> SetAddressAsync(Uri address, string key, string? existing, CancellationToken cancellationToken) =>
        Task.FromResult(new ProviderAnswer(false, "nothing answered at " + address.GetLeftPart(UriPartial.Authority) + ". Check that the server runs and the address is right"));
}
