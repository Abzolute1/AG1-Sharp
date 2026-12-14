using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Testing.Providers;

/// <summary>
/// An egress in memory: it records each request and answers it as the test says, without a socket. The adapters are
/// tested over it; the Host's real egress has its own tests, and the two meet in the end-to-end tests.
/// </summary>
public sealed class ScriptedEgress(Func<EgressRequest, CancellationToken, Task<EgressResponse>> answer) : IEgressClient
{
    private readonly List<EgressRequest> _sent = [];

    /// <summary>The requests sent, in order.</summary>
    public IReadOnlyList<EgressRequest> Sent => _sent;

    /// <summary>An egress that answers every request with <paramref name="body"/>, handed out in chunks as <paramref name="chunks"/> says.</summary>
    public static ScriptedEgress Serving(byte[] body, Func<int>? chunks = null, int status = 200, string contentType = "text/event-stream") =>
        new((_, _) => Task.FromResult(Response(new ChunkedStream(body, chunks ?? (static () => int.MaxValue)), status, contentType)));

    /// <summary>A response with <paramref name="body"/>, the status and the content type given, and any <paramref name="headers"/> after it.</summary>
    public static EgressResponse Response(Stream body, int status = 200, string contentType = "text/event-stream", params IReadOnlyList<KeyValuePair<string, string>> headers) =>
        new(status, [new("content-type", contentType), .. headers], body, Exchange.None);

    /// <inheritdoc />
    public Task<EgressResponse> SendAsync(EgressRequest request, CancellationToken cancellationToken)
    {
        _sent.Add(request);
        return answer(request, cancellationToken);
    }

    private sealed class Exchange : IDisposable
    {
        public static readonly Exchange None = new();

        public void Dispose()
        {
        }
    }
}
