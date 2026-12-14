using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Providers.Anthropic;

/// <summary>
/// The Anthropic Messages adapter (design spec P5.4 contract 5; plan revision 62,
/// design notes): the neutral request out through the egress port, the response's SSE
/// events in as neutral events while they arrive. It holds no key and opens no socket of its own.
/// </summary>
public sealed class AnthropicProvider : IModelProvider<ModelRequest, ModelEvent>
{
    private readonly IEgressClient _egress;
    private readonly TimeProvider _time;

    /// <summary>An adapter that sends through <paramref name="egress"/> and keeps its waits on <paramref name="time"/>.</summary>
    public AnthropicProvider(IEgressClient egress, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(egress);
        ArgumentNullException.ThrowIfNull(time);
        _egress = egress;
        _time = time;
    }

    /// <inheritdoc />
    /// <exception cref="Ag1Exception">
    /// <see cref="ErrorCodes.ProviderProfileInvalid"/>: the profile is not a valid Anthropic one;
    /// <see cref="ErrorCodes.ProviderRequestInvalid"/>: the request ends with an answer.
    /// </exception>
    public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Protocol != ProviderProtocol.Anthropic)
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"The profile '{profile.Id}' is not of the Anthropic protocol.");
        }

        if (profile.Check() is { } problem)
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"The profile '{profile.Id}' is not valid: {problem}.");
        }

        return StreamAsync(AnthropicRequest.Build(request, profile), profile, cancellationToken);
    }

    private async IAsyncEnumerable<ModelEvent> StreamAsync(EgressRequest outgoing, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var stream = new ProviderStream(_egress, outgoing, new AnthropicEvents(), profile, _time, cancellationToken);
        while (await stream.NextAsync().ConfigureAwait(false) is { } next)
        {
            yield return next;
        }
    }
}
