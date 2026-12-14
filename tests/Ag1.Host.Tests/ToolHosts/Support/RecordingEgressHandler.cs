using System.Collections.Concurrent;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Primitives;
using Ag1.Host.Egress;

namespace Ag1.Host.Tests.ToolHosts.Support;

/// <summary>An egress service that makes no request: it records what the connection hands it and answers each fetch with an empty 204.</summary>
internal sealed class RecordingEgressHandler : IEgressHandler
{
    /// <summary>Each fetch: who asked and under which id.</summary>
    public ConcurrentQueue<(EgressCaller Caller, ulong RequestId)> Fetches { get; } = new();

    /// <summary>Each cancel: who sent it and the id it names.</summary>
    public ConcurrentQueue<(EgressCaller Caller, ulong RequestId)> Cancels { get; } = new();

    /// <inheritdoc />
    public async Task FetchAsync(EgressCaller caller, ulong requestId, JsonElement? body, Func<Envelope, ValueTask> send)
    {
        Fetches.Enqueue((caller, requestId));
        await send(new Envelope(EnvelopeKind.Response, requestId, EgressMethods.Fetch, IpcBody.Encode(new EgressFetchResultBody(204, [], 0, Sha256Digest.Compute([]), false))));
    }

    /// <inheritdoc />
    public void Cancel(EgressCaller caller, JsonElement? body) => Cancels.Enqueue((caller, IpcBody.Decode<EgressCancelBody>(body).RequestId));
}
