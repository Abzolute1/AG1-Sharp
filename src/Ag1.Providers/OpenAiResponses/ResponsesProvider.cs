using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Providers.OpenAiResponses;

/// <summary>
/// The OpenAI Responses adapter (native adapters of 2026-12-03; never live-verified): the neutral request out through the egress
/// port, stateless, with the whole history in every request; the answer's SSE events in as neutral events while they arrive. It
/// holds no key and opens no socket of its own.
/// </summary>
public sealed class ResponsesProvider : IModelProvider<ModelRequest, ModelEvent>
{
    private readonly IEgressClient _egress;
    private readonly TimeProvider _time;

    /// <summary>An adapter that sends through <paramref name="egress"/> and keeps its waits on <paramref name="time"/>.</summary>
    public ResponsesProvider(IEgressClient egress, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(egress);
        ArgumentNullException.ThrowIfNull(time);
        _egress = egress;
        _time = time;
    }

    /// <inheritdoc />
    /// <exception cref="Ag1Exception">
    /// <see cref="ErrorCodes.ProviderProfileInvalid"/>: the profile is not a valid OpenAI Responses one;
    /// <see cref="ErrorCodes.ProviderRequestInvalid"/>: the request ends with an answer.
    /// </exception>
    public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Protocol != ProviderProtocol.OpenAiResponses)
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"The profile '{profile.Id}' is not of the OpenAI Responses protocol.");
        }

        if (profile.Check() is { } problem)
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"The profile '{profile.Id}' is not valid: {problem}.");
        }

        return StreamAsync(ResponsesRequest.Build(request, profile), profile, request.ImageToolForTurn()?.NativeFor(profile) == true, cancellationToken);
    }

    private async IAsyncEnumerable<ModelEvent> StreamAsync(EgressRequest outgoing, ProviderProfile profile, bool images, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var stream = new ProviderStream(_egress, outgoing, new ResponsesEvents(), profile, _time, cancellationToken, images);
        while (await stream.NextAsync().ConfigureAwait(false) is { } next)
        {
            yield return next;
        }
    }
}
