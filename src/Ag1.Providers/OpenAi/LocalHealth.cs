using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Providers.OpenAi;

/// <summary>
/// The local profile's health probe (design spec P5.4 contract 7, AS-11; plan revision 63,
/// design notes C5). It asks, for display only; it never reads the answer's body, and it
/// never starts, stops or configures the server.
/// </summary>
public static class LocalHealth
{
    /// <summary>The longest wait for an answer.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>Asks the local server <paramref name="profile"/> names how it is.</summary>
    /// <exception cref="Ag1Exception">
    /// <see cref="ErrorCodes.ProviderProfileInvalid"/>: the profile is not a valid local OpenAI-compatible one; a refusal
    /// by policy (offline, origin, address) propagates as the error it is.
    /// </exception>
    public static async Task<LocalHealthReport> ProbeAsync(IEgressClient egress, ProviderProfile profile, TimeProvider time, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(egress);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(time);
        if (!profile.Local || profile.Protocol != ProviderProtocol.OpenAiCompat || profile.Check() is not null)
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"The profile '{profile.Id}' is not a valid local OpenAI-compatible profile.");
        }

        var request = new EgressRequest("GET", OpenAiRequest.Endpoint(profile, "/health"), [], [], Body: null, EgressScope.Of(profile));
        using var timer = new CancellationTokenSource(Timeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timer.Token);
        try
        {
            EgressResponse response = await egress.SendAsync(request, linked.Token).ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                LocalHealthState state = response.Status switch
                {
                    200 => LocalHealthState.Ready,
                    503 => LocalHealthState.Loading,
                    404 or 405 or 501 => LocalHealthState.Absent,
                    _ => LocalHealthState.Failing,
                };
                return new LocalHealthReport(state, response.Status);
            }
        }
        catch (OperationCanceledException) when (timer.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return new LocalHealthReport(LocalHealthState.Unreachable, Status: null);
        }
        catch (Ag1Exception failed) when (failed.Code == ErrorCodes.ProviderConnectFailed || failed.Code == ErrorCodes.ProviderTransferFailed)
        {
            return new LocalHealthReport(LocalHealthState.Unreachable, Status: null);
        }
        catch (IOException) when (!cancellationToken.IsCancellationRequested)
        {
            return new LocalHealthReport(LocalHealthState.Unreachable, Status: null);
        }
    }
}
