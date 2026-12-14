using System.Buffers;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Providers;

/// <summary>
/// One read-only GET of a provider's own list or key-information endpoint (provider setup of 2026-12-03): the key check and the list
/// of models a key unlocks. It goes through the egress like every request, so the origin, the addresses and the key are checked
/// there; it is bounded by <see cref="Timeout"/> and <see cref="MaxBody"/>. A failed answer gives the provider's own words, cleaned
/// as any untrusted text is (redacted, without control characters, cut short); the body of a good one is handed back unread.
/// </summary>
public static class ProviderListing
{
    /// <summary>The longest the provider is waited for.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>The largest body read: a list of every model a router offers fits.</summary>
    public const int MaxBody = 8 * 1024 * 1024;

    /// <summary>Sends <paramref name="request"/> and reads its answer.</summary>
    /// <exception cref="Ag1Exception">
    /// The egress refused or failed (its message redacted there), the provider gave no answer within <see cref="Timeout"/>
    /// (<see cref="ErrorCodes.ProviderTimedOut"/>), or the body was larger than <see cref="MaxBody"/> (<see cref="ErrorCodes.ProviderResponseMalformed"/>).
    /// </exception>
    public static async Task<ListingAnswer> GetAsync(IEgressClient egress, EgressRequest request, TimeProvider time, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(egress);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(time);
        using var timer = new CancellationTokenSource(Timeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timer.Token);
        try
        {
            EgressResponse response = await egress.SendAsync(request, linked.Token).ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                if (response.Status is >= 200 and < 300)
                {
                    return new ListingAnswer(response.Status, await ReadAsync(response.Body, linked.Token).ConfigureAwait(false), null);
                }

                (_, string? words, _) = await ProviderFailure.ReadAsync(response.Body, linked.Token).ConfigureAwait(false);
                return new ListingAnswer(response.Status, null, words);
            }
        }
        catch (OperationCanceledException timedOut) when (timer.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new Ag1Exception(ErrorCodes.ProviderTimedOut, $"{request.Uri.GetLeftPart(UriPartial.Authority)} gave no answer within {Timeout.TotalSeconds:0} s.", timedOut);
        }
        catch (IOException failed) when (!cancellationToken.IsCancellationRequested)
        {
            throw new Ag1Exception(ErrorCodes.ProviderTransferFailed, $"The answer of {request.Uri.GetLeftPart(UriPartial.Authority)} broke off ({failed.GetType().Name}).", failed);
        }
    }

    /// <summary>The words of a provider's failure, cleaned as <see cref="ProviderFailure"/> cleans them.</summary>
    public static string? Clean(string? words) => ProviderFailure.Clean(words);

    private static async Task<byte[]> ReadAsync(Stream body, CancellationToken cancellationToken)
    {
        var read = new ArrayBufferWriter<byte>();
        byte[] chunk = new byte[64 * 1024];
        int got;
        while ((got = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (read.WrittenCount + (long)got > MaxBody)
            {
                throw new Ag1Exception(ErrorCodes.ProviderResponseMalformed, $"The provider's list is larger than {MaxBody / (1024 * 1024)} MiB; it was not read.");
            }

            read.Write(chunk.AsSpan(0, got));
        }

        return read.WrittenSpan.ToArray();
    }
}
