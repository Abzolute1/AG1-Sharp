using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Domain.Providers.Pricing;
using Ag1.Kernel;

namespace Ag1.Host.Providers;

/// <summary>
/// The model of each session of the Host (audit 2026-12-02, P1, P9 and P11): before every turn a session is given the options of the
/// profile the owner chose for it, with its effort and with the window its server reports, so that a switch, and a window learned
/// late, take effect at the next turn while the Host runs. Every request goes through one <see cref="ProviderSwitch"/>.
/// </summary>
internal sealed class SessionModels : ISessionConfiguration
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, HostProvider> _providers = new(StringComparer.Ordinal);
    private readonly KernelOptions _host;
    private readonly IEgressClient _egress;
    private readonly TimeProvider _time;

    /// <summary>Sessions over <paramref name="catalog"/>, whose options start from <paramref name="host"/>.</summary>
    public SessionModels(ModelCatalog catalog, KernelOptions host, IEgressClient egress, TimeProvider time)
    {
        Catalog = catalog;
        _host = host;
        _egress = egress;
        _time = time;
        Switch = new ProviderSwitch(egress, time, catalog.Directory is { } directory ? directory.MarkTested : null);
    }

    /// <summary>
    /// Brings the providers up to date before they are listed (provider setup of 2026-12-03): which keys the vault holds, the owner's
    /// profiles' among them, and which servers answer on this PC, each at most as often as the directory allows.
    /// </summary>
    public Task RefreshAsync(CancellationToken cancellationToken) =>
        Catalog.Directory?.RefreshAsync(OwnerSecrets(), force: false, cancellationToken) ?? Task.CompletedTask;

    /// <summary>The vault names of the owner's profiles' keys.</summary>
    private IEnumerable<string> OwnerSecrets() =>
        [.. Catalog.View().Profiles.Where(static entry => !entry.BuiltIn && !entry.Discovered).Select(static entry => entry.Profile.SecretRef).OfType<string>()];

    /// <summary>The profiles and the choices.</summary>
    public ModelCatalog Catalog { get; }

    /// <summary>The model and tokenizer of every session.</summary>
    public ProviderSwitch Switch { get; }

    /// <summary>The agents limit and Ultra switch of every session (parallel subagents of 2026-12-03); none for a Host composed without them.</summary>
    public Agents.AgentSettings? Agents { get; init; }

    /// <summary>The skills the owner installed and enabled (2026-12-10); none for a Host composed without them.</summary>
    public Skills.SkillLibrary? Skills { get; init; }

    /// <summary>Forgets what is kept of a session that was closed: its model's choice and the source of its skills.</summary>
    public void Forget(SessionId session)
    {
        Catalog.Forget(session);
        Skills?.Shelves.Forget(session);
    }

    /// <summary>
    /// The options of a session being created (2026-12-03): it is given the defaults of new sessions as its own, so that a later change
    /// of them leaves it as it is: the default model, at the level the owner gives new sessions of that model, and Ultra where the
    /// owner turned it on for new sessions and the model offers it.
    /// </summary>
    public ValueTask<KernelOptions> CreatedAsync(SessionId session, CancellationToken cancellationToken)
    {
        (ProviderProfile? profile, _) = Catalog.For(session, pin: true);
        if (Agents is { DefaultUltra: true } agents && profile is not null && Ag1.Host.Agents.UltraOffer.Offered(Catalog, profile))
        {
            agents.SetSession(session, agents: null, followDefault: false, ultra: true);
        }

        return OptionsAsync(session, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// A session that has no choice yet is given the default as its own here, the first time it is asked for, so that a later change
    /// of the default leaves it as it is. With no model at all its options send to <see cref="ProviderSwitch.Unchosen"/>.
    /// </remarks>
    public async ValueTask<KernelOptions> OptionsAsync(SessionId session, CancellationToken cancellationToken)
    {
        // What the vault and this PC hold is looked at again in the background, never on the way of a turn.
        Catalog.Directory?.RefreshInBackground(OwnerSecrets());
        (ProviderProfile? profile, Contracts.Model.ModelEffort effort) = Catalog.For(session, pin: true);
        if (profile is null)
        {
            return _host with { Provider = ProviderSwitch.Unchosen };
        }

        KernelOptions options = await ProviderOf(profile).OptionsForAsync(_host, cancellationToken).ConfigureAwait(false);
        options = options with { Effort = effort, OfferEffort = OfferEffort.Of(Catalog.View().FactsOf(profile.Id)), Metered = MeteredOf(profile) };

        // The agents limit and, where the model offers it, Ultra (parallel subagents of 2026-12-03).
        return Agents is { } agents ? agents.Apply(session, options, Ag1.Host.Agents.UltraOffer.Offered(Catalog, profile)) : options;
    }

    /// <summary>
    /// What the cost meter records the session's requests with (2026-12-03): the catalog's provider and the model's price at this turn,
    /// for a profile the catalog knows; nothing at all for a self-hosted one, which costs nothing; and the profile's id with no price
    /// otherwise, so that only its tokens are counted.
    /// </summary>
    private MeteredModel MeteredOf(ProviderProfile profile)
    {
        if (Catalog.View().FactsOf(profile.Id).Model?.Facts is { } known)
        {
            return new MeteredModel(known.ProviderId, profile.Model, profile.SelfHosted ? ModelPrice.Nothing : known.Price);
        }

        return new MeteredModel(profile.SelfHosted ? ProviderWordsLocal : profile.Id, profile.Model, profile.SelfHosted ? ModelPrice.Nothing : null);
    }

    /// <summary>The provider a self-hosted profile the catalog does not know is counted under.</summary>
    private const string ProviderWordsLocal = "local";

    /// <summary>The name of the model a self-hosted profile's server serves, asked at most once a minute (C34); null otherwise.</summary>
    public async Task<(ProviderProfile Profile, string? Name)> ServedAsync(ProviderProfile profile, CancellationToken cancellationToken)
    {
        HostProvider provider = ProviderOf(profile);
        Task<string?> name = provider.ServedAsync(cancellationToken);
        Task<ProviderProfile> effective = provider.EffectiveAsync(cancellationToken);
        await Task.WhenAll(name, effective).ConfigureAwait(false);
        return (await effective.ConfigureAwait(false), await name.ConfigureAwait(false));
    }

    /// <summary>The adapters of <paramref name="profile"/>, kept while the profile stays as it is, so that what they learned is kept.</summary>
    private HostProvider ProviderOf(ProviderProfile profile)
    {
        lock (_gate)
        {
            if (!_providers.TryGetValue(profile.Id, out HostProvider? known) || known.Profile != profile)
            {
                known = HostProvider.Create(profile, _egress, _time);
                _providers[profile.Id] = known;
            }

            return known;
        }
    }
}
