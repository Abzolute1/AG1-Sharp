using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Host.Sessions;
using Ag1.Providers.Anthropic;
using Ag1.Providers.Gemini;
using Ag1.Providers.OpenAi;
using Ag1.Providers.OpenAiResponses;

namespace Ag1.Host.Providers;

/// <summary>
/// The model and the tokenizer of every session of the Host (audit 2026-12-02, P1): each request goes to the adapter of the protocol
/// of the profile it is sent with, so that a session's model can change between two turns without new ports. A session with no model
/// chosen is sent with <see cref="Unchosen"/>, which nothing is sent to: its request ends with the typed error that says how to choose.
/// </summary>
internal sealed class ProviderSwitch : IModelProvider<ModelRequest, ModelEvent>, ITokenCounter
{
    private readonly AnthropicProvider _anthropic;
    private readonly OpenAiCompatProvider _openAi;
    private readonly ResponsesProvider _responses;
    private readonly GeminiProvider _gemini;
    private readonly LocalTokenizer _tokens;
    private readonly UnavailableModelProvider _unavailable = new();
    private readonly Action<ProviderProfile>? _completed;

    /// <summary>
    /// A switch whose adapters send through <paramref name="egress"/>, telling <paramref name="completed"/> of each response that ended
    /// as a whole, so that a provider stops being untested (provider setup of 2026-12-03).
    /// </summary>
    public ProviderSwitch(IEgressClient egress, TimeProvider time, Action<ProviderProfile>? completed = null)
    {
        _anthropic = new AnthropicProvider(egress, time);
        _openAi = new OpenAiCompatProvider(egress, time);
        _responses = new ResponsesProvider(egress, time);
        _gemini = new GeminiProvider(egress, time);
        _tokens = new LocalTokenizer(egress, time);
        _completed = completed;
    }

    /// <summary>The profile of a session that has no model: known by reference, never reached.</summary>
    public static ProviderProfile Unchosen { get; } = new("unchosen", ProviderProtocol.OpenAiCompat, new Uri("http://127.0.0.1:9"), "unchosen", 200_000, 32_768, Local: true);

    /// <inheritdoc />
    public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (ReferenceEquals(profile, Unchosen))
        {
            return _unavailable.StreamAsync(request, profile, cancellationToken);
        }

        IAsyncEnumerable<ModelEvent> events = profile.Protocol switch
        {
            ProviderProtocol.Anthropic => _anthropic.StreamAsync(request, profile, cancellationToken),
            ProviderProtocol.OpenAiResponses => _responses.StreamAsync(request, profile, cancellationToken),
            ProviderProtocol.Gemini => _gemini.StreamAsync(request, profile, cancellationToken),
            _ => _openAi.StreamAsync(request, profile, cancellationToken),
        };
        return _completed is null ? events : ObservedAsync(events, profile, cancellationToken);
    }

    /// <summary>The events as they come, telling of the stop that ends a response whole.</summary>
    private async IAsyncEnumerable<ModelEvent> ObservedAsync(IAsyncEnumerable<ModelEvent> events, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (ModelEvent next in events.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (next is Stop)
            {
                _completed!(profile);
            }

            yield return next;
        }
    }

    /// <inheritdoc />
    public Task<int?> CountAsync(string text, ProviderProfile profile, CancellationToken cancellationToken) =>
        ReferenceEquals(profile, Unchosen) ? Task.FromResult<int?>(null) : _tokens.CountAsync(text, profile, cancellationToken);
}
