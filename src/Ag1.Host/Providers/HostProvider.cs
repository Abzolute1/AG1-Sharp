using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Kernel;
using Ag1.Providers.Anthropic;
using Ag1.Providers.Gemini;
using Ag1.Providers.OpenAi;
using Ag1.Providers.OpenAiResponses;

namespace Ag1.Host.Providers;

/// <summary>
/// The provider the Host chose for its sessions (plan revision 68, design notes C1 to C3):
/// the profile, its adapter over the Host's provider egress, and, for a local profile, the server's tokenizer.
/// </summary>
internal sealed class HostProvider
{
    /// <summary>How long a served model's name is kept before the server is asked again (C34).</summary>
    public static readonly TimeSpan ServedFor = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How soon a server that has not reported its window is asked again (audit 2026-12-02, P9): at the next turn after this, so that
    /// a session's creation and its first turn ask once, and a session made before the model loaded learns its window a turn later.
    /// </summary>
    public static readonly TimeSpan AskWindowAgainAfter = TimeSpan.FromSeconds(5);

    private readonly ServedModel? _served;
    private readonly ServedWindow? _window;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private string? _servedName;
    private DateTimeOffset _servedAt = DateTimeOffset.MinValue;
    private int? _windowTokens;
    private DateTimeOffset _windowAt = DateTimeOffset.MinValue;
    private DateTimeOffset _windowAskedAt = DateTimeOffset.MinValue;

    private HostProvider(ProviderProfile profile, IModelProvider<ModelRequest, ModelEvent> model, ITokenCounter? tokens, ServedModel? served, ServedWindow? window, TimeProvider time)
    {
        _window = window;
        Profile = profile;
        Model = model;
        Tokens = tokens;
        _served = served;
        _time = time;
    }

    /// <summary>The built-in profiles, as this build ships them in <c>BuiltInProfiles.json</c> (audit 2026-12-02, P1).</summary>
    public static IReadOnlyList<ProviderProfile> BuiltIn => ProfileCodec.BuiltIn;

    /// <summary>The profile every request goes with.</summary>
    public ProviderProfile Profile { get; }

    /// <summary>The adapter of the profile's protocol.</summary>
    public IModelProvider<ModelRequest, ModelEvent> Model { get; }

    /// <summary>The local server's tokenizer, for a local profile; null for a remote one, which is never asked.</summary>
    public ITokenCounter? Tokens { get; }

    /// <summary>The built-in profile <paramref name="name"/> names, or null when it names none (unset or blank).</summary>
    /// <exception cref="Ag1Exception">With <c>AG1-PRV-007</c>: <paramref name="name"/> is not a built-in profile.</exception>
    public static ProviderProfile? Choose(string? name) => Choose(name, BuiltIn);

    /// <summary>
    /// The profile of <paramref name="known"/> that <paramref name="name"/>, the value of <c>AG1S_PROVIDER</c>, names, or null when
    /// it names none (unset or blank); a built-in profile or one of the owner's store (audit 2026-12-02, P1).
    /// </summary>
    /// <exception cref="Ag1Exception">With <c>AG1-PRV-007</c>: <paramref name="name"/> is none of them.</exception>
    public static ProviderProfile? Choose(string? name, IReadOnlyList<ProviderProfile> known)
    {
        ArgumentNullException.ThrowIfNull(known);
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        return known.FirstOrDefault(profile => string.Equals(profile.Id, name.Trim(), StringComparison.Ordinal))
            ?? throw new Ag1Exception(
                ErrorCodes.ProviderProfileInvalid,
                $"{HostEnvironment.ProviderVariable} names no provider profile; it may be {string.Join(", ", known.Select(static profile => profile.Id))}.");
    }

    /// <summary>The profile's adapter, and its tokenizer when it is local, sending through <paramref name="egress"/>.</summary>
    /// <exception cref="Ag1Exception">With <c>AG1-PRV-007</c>: the profile is not valid.</exception>
    public static HostProvider Create(ProviderProfile profile, IEgressClient egress, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Check() is { } problem)
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"The profile '{profile.Id}' is not valid: {problem}.");
        }

        IModelProvider<ModelRequest, ModelEvent> model = profile.Protocol switch
        {
            ProviderProtocol.Anthropic => new AnthropicProvider(egress, time),
            ProviderProtocol.OpenAiResponses => new ResponsesProvider(egress, time),
            ProviderProtocol.Gemini => new GeminiProvider(egress, time),
            _ => new OpenAiCompatProvider(egress, time),
        };
        // A server on the owner's network is asked for its model and window as one on this machine is (audit 2026-12-02, P1).
        return new HostProvider(profile, model, profile.Local ? new LocalTokenizer(egress, time) : null, profile.SelfHosted ? new ServedModel(egress, time) : null, profile.SelfHosted ? new ServedWindow(egress, time) : null, time);
    }

    /// <summary>
    /// The name of the model a local server serves (plan revision 89, C34): asked at most once a minute, kept between; null for a
    /// remote profile and whenever the server does not answer.
    /// </summary>
    public async Task<string?> ServedAsync(CancellationToken cancellationToken)
    {
        if (_served is null)
        {
            return null;
        }

        lock (_gate)
        {
            if (_time.GetUtcNow() - _servedAt < ServedFor)
            {
                return _servedName;
            }
        }

        string? name = await _served.AskAsync(Profile, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            // Only a name is kept: a server not reached yet, or still loading, is asked again at once (plan revision 139).
            _servedName = name;
            _servedAt = name is null ? DateTimeOffset.MinValue : _time.GetUtcNow();
        }

        return name;
    }

    /// <summary>
    /// The Kernel's options for a session that talks to this provider: the Host's, with the profile, its id and model
    /// (so that the configuration key follows the profile), its window, its output limit up to the Kernel's ceiling (audit 2026-12-02
    /// G5), and calibration on (plan revision 65, C3 and C6).
    /// </summary>
    public KernelOptions OptionsFrom(KernelOptions host) => OptionsFrom(host, Profile);

    /// <summary>
    /// The options of a session starting now (plan revision 121, design notes C20): for a local profile whose
    /// server reports a smaller window than the profile's (<c>/props</c>), the server's, its output limit at most half of it,
    /// so that the context compiler never budgets for tokens the server does not have; otherwise the profile's own.
    /// </summary>
    public async Task<KernelOptions> OptionsForAsync(KernelOptions host, CancellationToken cancellationToken) =>
        OptionsFrom(host, await EffectiveAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>The limits both the picker and the context compiler may rely on for this server.</summary>
    public async Task<ProviderProfile> EffectiveAsync(CancellationToken cancellationToken)
    {
        int? served = await WindowAsync(cancellationToken).ConfigureAwait(false);
        return served is { } window && window < Profile.ContextWindow
            ? Profile with { ContextWindow = window, MaxOutputTokens = Math.Min(Profile.MaxOutputTokens, window / 2) }
            : Profile;
    }

    /// <summary>
    /// The window the server reports (audit 2026-12-02, P9): asked again at a turn while it has not answered, at most once in
    /// <see cref="AskWindowAgainAfter"/>, so that a session made before the model loaded learns its window as soon as the server knows
    /// it; once known, kept for <see cref="ServedFor"/>
    /// and then asked again, so that a server started again with another window is noticed. A server that stops answering leaves
    /// the window last known.
    /// </summary>
    private async Task<int?> WindowAsync(CancellationToken cancellationToken)
    {
        if (_window is null)
        {
            return null;
        }

        lock (_gate)
        {
            DateTimeOffset now = _time.GetUtcNow();
            if (_windowTokens is not null ? now - _windowAt < ServedFor : now - _windowAskedAt < AskWindowAgainAfter)
            {
                return _windowTokens;
            }

            _windowAskedAt = now;
        }

        int? asked = await _window.AskAsync(Profile, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            if (asked is not null)
            {
                (_windowTokens, _windowAt) = (asked, _time.GetUtcNow());
            }

            return asked ?? _windowTokens;
        }
    }

    /// <summary>The options of <paramref name="profile"/>, with the effort it names, or high when it names none: the main loop's default (audit 2026-12-02, P11).</summary>
    private static KernelOptions OptionsFrom(KernelOptions host, ProviderProfile profile) => host with
    {
        Provider = profile,
        ModelProfile = profile.Id,
        Model = profile.Model,
        Context = host.Context with { WindowTokens = profile.ContextWindow },
        CalibrateTokens = true,
        Effort = ModelEffortWords.TryParse(profile.Effort, out ModelEffort effort) ? effort : ModelEffort.High,

        // The output limit is the profile's, at most its ceiling and the Kernel's (audit 2026-12-02 G5; row D-P8-105).
        MaxOutputTokens = KernelOptions.OutputLimitOf(profile),
    };
}
