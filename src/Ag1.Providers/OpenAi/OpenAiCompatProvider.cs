using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Providers.OpenAi;

/// <summary>
/// The OpenAI-compatible Chat Completions adapter, the local llama.cpp profile's among others (design spec P5.4
/// contracts 6 and 7, T-42; plan revision 63, design notes): the neutral request out through
/// the egress port, the response's chunks in as neutral events while they arrive. It holds no key, opens no socket of
/// its own, and never starts, stops or configures a server: it attaches.
/// </summary>
public sealed class OpenAiCompatProvider : IModelProvider<ModelRequest, ModelEvent>
{
    private readonly IEgressClient _egress;
    private readonly TimeProvider _time;

    /// <summary>An adapter that sends through <paramref name="egress"/> and keeps its waits on <paramref name="time"/>.</summary>
    public OpenAiCompatProvider(IEgressClient egress, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(egress);
        ArgumentNullException.ThrowIfNull(time);
        _egress = egress;
        _time = time;
    }

    /// <inheritdoc />
    /// <exception cref="Ag1Exception">
    /// <see cref="ErrorCodes.ProviderProfileInvalid"/>: the profile is not a valid OpenAI-compatible one;
    /// <see cref="ErrorCodes.ProviderRequestInvalid"/>: the request ends with an answer.
    /// </exception>
    public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Protocol != ProviderProtocol.OpenAiCompat)
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"The profile '{profile.Id}' is not of the OpenAI-compatible protocol.");
        }

        if (profile.Check() is { } problem)
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"The profile '{profile.Id}' is not valid: {problem}.");
        }

        return StreamAsync(OpenAiRequest.Build(request, profile), profile, cancellationToken);
    }

    private async IAsyncEnumerable<ModelEvent> StreamAsync(EgressRequest outgoing, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var stream = new ProviderStream(_egress, outgoing, new OpenAiEvents(), profile, _time, cancellationToken);
        while (await stream.NextAsync().ConfigureAwait(false) is { } next)
        {
            yield return next;
        }
    }
}
