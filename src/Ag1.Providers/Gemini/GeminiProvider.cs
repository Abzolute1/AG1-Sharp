using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Providers.Gemini;

/// <summary>
/// The Gemini adapter, <c>streamGenerateContent</c> with server-sent events (native adapters of 2026-12-03; built from Google's
/// documentation of 2026-12-03 and never live-verified): the neutral request out through the egress port, the response's chunks in
/// as neutral events while they arrive. It holds no key and opens no socket of its own.
/// </summary>
public sealed class GeminiProvider : IModelProvider<ModelRequest, ModelEvent>
{
    /// <summary>The random bytes in the nonce that keeps the call ids one response makes apart from every other's.</summary>
    private const int NonceBytes = 8;

    private readonly IEgressClient _egress;
    private readonly TimeProvider _time;
    private readonly IRandomSource _random;

    /// <summary>
    /// An adapter that sends through <paramref name="egress"/>, keeps its waits on <paramref name="time"/> and draws the nonce of the
    /// ids it makes for calls Gemini gave none from <paramref name="random"/>, the operating system's generator when none is given.
    /// </summary>
    public GeminiProvider(IEgressClient egress, TimeProvider time, IRandomSource? random = null)
    {
        ArgumentNullException.ThrowIfNull(egress);
        ArgumentNullException.ThrowIfNull(time);
        _egress = egress;
        _time = time;
        _random = random ?? new CryptoRandomSource();
    }

    /// <inheritdoc />
    /// <exception cref="Ag1Exception">
    /// <see cref="ErrorCodes.ProviderProfileInvalid"/>: the profile is not a valid Gemini one;
    /// <see cref="ErrorCodes.ProviderRequestInvalid"/>: the request ends with an answer, or holds a tool result that answers no earlier call.
    /// </exception>
    public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Protocol != ProviderProtocol.Gemini)
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"The profile '{profile.Id}' is not of the Gemini protocol.");
        }

        if (profile.Check() is { } problem)
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"The profile '{profile.Id}' is not valid: {problem}.");
        }

        return StreamAsync(GeminiRequest.Build(request, profile), profile, Nonce(), cancellationToken);
    }

    private string Nonce()
    {
        Span<byte> bytes = stackalloc byte[NonceBytes];
        _random.Fill(bytes);
        return Convert.ToHexStringLower(bytes);
    }

    private async IAsyncEnumerable<ModelEvent> StreamAsync(EgressRequest outgoing, ProviderProfile profile, string nonce, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var stream = new ProviderStream(_egress, outgoing, new GeminiEvents(nonce), profile, _time, cancellationToken);
        while (await stream.NextAsync().ConfigureAwait(false) is { } next)
        {
            yield return next;
        }
    }
}
