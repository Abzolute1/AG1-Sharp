using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Host.Egress;

/// <summary>
/// What the Host says to a tool host on <c>egress.fetch</c> (design spec §7.6): the request's shape checked before anything is
/// recorded, a refusal, a failure recorded through the operation's ledger, and the answer in chunks. Split from <see cref="EgressService"/>
/// with no change of meaning.
/// </summary>
internal static class EgressWire
{
    internal static Task RefuseAsync(Func<Envelope, ValueTask> send, ulong requestId, ErrorCode code, string message) =>
        SendQuietlyAsync(send, new Envelope(EnvelopeKind.Error, requestId, EgressMethods.Fetch, IpcBody.Encode(new ErrorBody(code.Value, message))));

    /// <summary>Sends an envelope; a tool host that is gone can no longer be told, which changes nothing that was recorded.</summary>
    internal static async Task SendQuietlyAsync(Func<Envelope, ValueTask> send, Envelope envelope)
    {
        try
        {
            await send(envelope).ConfigureAwait(false);
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException or Ag1Exception)
        {
            // The connection closed; the request is recorded either way.
        }
    }

    /// <summary>The request's shape (§7.6, error -011), checked before anything is recorded.</summary>
    internal static EgressShaped? Shape(JsonElement? body)
    {
        EgressFetchBody fetch;
        try
        {
            fetch = IpcBody.Decode<EgressFetchBody>(body);
        }
        catch (FrameProtocolException)
        {
            return null;
        }

        try
        {
            KeyValuePair<string, string>[] headers = [.. fetch.Headers.Select(static header => new KeyValuePair<string, string>(header.Name, header.Value))];
            EgressDestination destination = EgressRequestRules.Check(fetch.Method, fetch.Target, headers, fetch.Body is not null, fetch.MaxResponseBytes);
            return EgressMessages.Decode(fetch.Body) is { } decoded
                ? new EgressShaped(fetch, destination, headers, decoded, Failure: null)
                : new EgressShaped(fetch, destination, headers, [], new Ag1Exception(ErrorCodes.EgressRequestInvalid, "The request body is not base64."));
        }
        catch (Ag1Exception malformed) when (malformed.Code == ErrorCodes.EgressRequestInvalid)
        {
            return new EgressShaped(fetch, null!, [], [], malformed);
        }
    }

    internal static async Task FailAsync(IEgressLedger ledger, int seq, ErrorCode code, Func<Envelope, ValueTask> send, ulong requestId)
    {
        await ledger.FailedAsync(seq, code.Value).ConfigureAwait(false);
        await RefuseAsync(send, requestId, code, code == ErrorCodes.EgressConnectFailed ? "No secured connection came about." : "The transfer failed or was stopped.").ConfigureAwait(false);
    }

    /// <summary>The response, then the body in chunks of at most 64 KiB; an empty body has none.</summary>
    internal static async Task AnswerAsync(Func<Envelope, ValueTask> send, ulong requestId, EgressExchange exchange, Sha256Digest digest)
    {
        var result = new EgressFetchResultBody(exchange.Status, [.. exchange.Headers.Select(static header => new EgressHeaderBody(header.Key, header.Value))], exchange.Body.Length, digest, exchange.Truncated);
        try
        {
            await send(new Envelope(EnvelopeKind.Response, requestId, EgressMethods.Fetch, IpcBody.Encode(result))).ConfigureAwait(false);
            long seq = 0;
            for (int offset = 0; offset < exchange.Body.Length; offset += EgressMessages.MaxChunkBytes)
            {
                ReadOnlySpan<byte> piece = exchange.Body.AsSpan(offset, Math.Min(EgressMessages.MaxChunkBytes, exchange.Body.Length - offset));
                await send(new Envelope(EnvelopeKind.Event, requestId, EgressMethods.Chunk, IpcBody.Encode(EgressMessages.ToChunk(requestId, seq++, piece)))).ConfigureAwait(false);
            }
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException or Ag1Exception)
        {
            // The tool host is gone. What came back is recorded and stored all the same.
        }
    }

    /// <summary>The name a denial is recorded under, such as <c>EgressPrivateAddress</c>.</summary>
    internal static string Name(ErrorCode code) => EgressNames.Of[code.Value];

    private static class EgressNames
    {
        public static readonly Dictionary<string, string> Of = new(StringComparer.Ordinal)
        {
            [ErrorCodes.EgressNotInOperation.Value] = nameof(ErrorCodes.EgressNotInOperation),
            [ErrorCodes.EgressOutsideOperation.Value] = nameof(ErrorCodes.EgressOutsideOperation),
            [ErrorCodes.EgressSchemeDenied.Value] = nameof(ErrorCodes.EgressSchemeDenied),
            [ErrorCodes.EgressAddressLiteral.Value] = nameof(ErrorCodes.EgressAddressLiteral),
            [ErrorCodes.EgressPrivateAddress.Value] = nameof(ErrorCodes.EgressPrivateAddress),
            [ErrorCodes.EgressNotAllowed.Value] = nameof(ErrorCodes.EgressNotAllowed),
            [ErrorCodes.EgressLimitExceeded.Value] = nameof(ErrorCodes.EgressLimitExceeded),
            [ErrorCodes.EgressNameNotResolved.Value] = nameof(ErrorCodes.EgressNameNotResolved),
            [ErrorCodes.EgressNameNotPublic.Value] = nameof(ErrorCodes.EgressNameNotPublic),
        };
    }
}
