using System.Net;
using System.Net.Http.Headers;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Providers;

namespace Ag1.Host.Egress;

/// <summary>
/// The one adapter that talks to the network for tools (design spec §7.6, "Component", "Also fixed"; §10.3).
/// It sends one HTTP/1.1 request over a stream the connector has opened to the address the Host checked, and
/// reads the answer. Nothing is resolved here, no proxy is used, a redirect is handed back and not followed,
/// nothing is decompressed, no cookie is kept, and the Host adds no header but <c>Host</c> and <c>User-Agent</c>.
/// </summary>
internal sealed class PinnedHttpEgress
{
    /// <summary>The <c>User-Agent</c> of every request: what asked, and nothing about the build.</summary>
    public const string UserAgent = "ag1s";

    /// <summary>The most bytes of response headers that are read, in KiB.</summary>
    public const int MaxResponseHeadersKiB = 64;

    private const int ReadBuffer = 64 * 1024;

    // Headers that belong to one connection and not to the message (RFC 9110 §7.6.1), and the cookies the Host keeps from tools.
    private static readonly string[] Withheld = ["Set-Cookie", "Set-Cookie2", "Connection", "Keep-Alive", "Proxy-Connection", "Proxy-Authenticate", "TE", "Trailer", "Transfer-Encoding", "Upgrade"];

    private readonly IEgressConnector _connector;

    public PinnedHttpEgress(IEgressConnector connector) => _connector = connector;

    /// <summary>Sends the request to <paramref name="address"/> and reads the answer.</summary>
    /// <exception cref="Ag1Exception">
    /// <see cref="ErrorCodes.EgressConnectFailed"/> when no secured connection came about;
    /// <see cref="ErrorCodes.EgressTransferFailed"/> when the request or the answer failed after it had.
    /// </exception>
    /// <exception cref="OperationCanceledException">The request was stopped.</exception>
    public async Task<EgressExchange> SendAsync(
        EgressDestination destination,
        IPAddress address,
        string method,
        IReadOnlyList<KeyValuePair<string, string>> headers,
        byte[]? body,
        int maxResponseBytes,
        CancellationToken cancellationToken)
    {
        bool connected = false;
        using var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            MaxResponseHeadersLength = MaxResponseHeadersKiB,
            MaxConnectionsPerServer = 1,
            PreAuthenticate = false,
            Credentials = null,
            ActivityHeadersPropagator = null,
            ConnectCallback = async (_, token) =>
            {
                Stream stream = await _connector.ConnectAsync(address, destination.Host, token).ConfigureAwait(false);
                connected = true;
                return stream;
            },
        };
        using var invoker = new HttpMessageInvoker(handler, disposeHandler: false);

        // The connector's stream is already secured, so the handler is told plain http and adds no TLS of its own.
        // The host is the name either way, so Host and the request line are those of the URL.
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri("http://" + destination.Host + destination.PathAndQuery))
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Content = Content(body, headers),
        };
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        foreach (KeyValuePair<string, string> header in headers.Where(static header => !IsContentType(header.Key)))
        {
            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        try
        {
            using HttpResponseMessage response = await invoker.SendAsync(request, cancellationToken).ConfigureAwait(false);
            (byte[] received, bool truncated) = await ReadAsync(response.Content, maxResponseBytes, cancellationToken).ConfigureAwait(false);
            return new EgressExchange((int)response.StatusCode, Given(response), received, truncated);
        }
        catch (HttpRequestException failed) when (!cancellationToken.IsCancellationRequested)
        {
            throw connected
                ? new Ag1Exception(ErrorCodes.EgressTransferFailed, "The request or its answer failed.", failed)
                : new Ag1Exception(ErrorCodes.EgressConnectFailed, "No secured connection to the checked address came about.", failed);
        }
        catch (IOException failed) when (!cancellationToken.IsCancellationRequested)
        {
            throw new Ag1Exception(ErrorCodes.EgressTransferFailed, "The answer could not be read.", failed);
        }
    }

    /// <summary>
    /// Sends one request through the pooled handler <paramref name="lease"/> holds and returns the answer as it arrives (P5.4
    /// contract 3; plan revision 61, C3; audit 2026-12-02, P10): the provider's path. As for a tool, nothing is resolved here, no
    /// proxy is used, no redirect followed, nothing decompressed and no cookie kept; <paramref name="authority"/> is the request's
    /// host, with its port when that is not the scheme's. The response owns the lease, and disposing it ends the exchange and
    /// gives the connection back to the pool.
    /// </summary>
    /// <exception cref="HttpRequestException">The connection or the request failed.</exception>
    /// <exception cref="OperationCanceledException">The request was stopped.</exception>
    public static async Task<EgressResponse> StreamAsync(
        ProviderPool.Lease lease,
        string authority,
        string pathAndQuery,
        string method,
        IReadOnlyList<KeyValuePair<string, string>> headers,
        ReadOnlyMemory<byte>? body,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        Exchange? exchange = new(lease, new Uri("http://" + authority + pathAndQuery), method, headers, body);
        try
        {
            (int status, List<KeyValuePair<string, string>> given, Stream received) = await exchange.SendAsync(cancellationToken).ConfigureAwait(false);
            var response = new EgressResponse(status, given, received, exchange);
            exchange = null;
            return response;
        }
        finally
        {
            // Owned by the response once it exists.
            exchange?.Dispose();
        }
    }

    private static bool IsContentType(string name) => string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase);

    /// <summary>The body, with the tool's <c>Content-Type</c> on it; none for a request without either.</summary>
    private static ByteArrayContent? Content(byte[]? body, IReadOnlyList<KeyValuePair<string, string>> headers)
    {
        string? type = headers.Where(static header => IsContentType(header.Key)).Select(static header => header.Value).FirstOrDefault();
        if (body is null && type is null)
        {
            return null;
        }

        var content = new ByteArrayContent(body ?? []);
        if (type is not null)
        {
            content.Headers.TryAddWithoutValidation("Content-Type", type);
        }

        return content;
    }

    /// <summary>Reads at most <paramref name="max"/> bytes, and whether there were more.</summary>
    private static async Task<(byte[] Body, bool Truncated)> ReadAsync(HttpContent content, int max, CancellationToken cancellationToken)
    {
        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var kept = new MemoryStream();
            byte[] buffer = new byte[ReadBuffer];
            while (true)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    return (kept.ToArray(), false);
                }

                int room = max - (int)kept.Length;
                await kept.WriteAsync(buffer.AsMemory(0, Math.Min(read, room)), cancellationToken).ConfigureAwait(false);
                if (read > room)
                {
                    return (kept.ToArray(), true);
                }
            }
        }
    }

    /// <summary>The response's headers as they came, without those that belong to the connection or set cookies.</summary>
    private static List<KeyValuePair<string, string>> Given(HttpResponseMessage response)
    {
        HashSet<string> named = new(Withheld, StringComparer.OrdinalIgnoreCase);
        if (response.Headers.NonValidated.TryGetValues("Connection", out HeaderStringValues listed))
        {
            foreach (string token in listed.SelectMany(static value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            {
                named.Add(token);
            }
        }

        var given = new List<KeyValuePair<string, string>>();
        foreach (KeyValuePair<string, HeaderStringValues> header in response.Headers.NonValidated.Concat(response.Content.Headers.NonValidated))
        {
            if (!named.Contains(header.Key))
            {
                given.AddRange(header.Value.Select(value => new KeyValuePair<string, string>(header.Key, value)));
            }
        }

        return given;
    }

    /// <summary>One streamed exchange: the lease on the pooled handler that holds its connection, its request and its response, ended together.</summary>
    private sealed class Exchange : IDisposable
    {
        private readonly ProviderPool.Lease _lease;
        private readonly HttpRequestMessage _request;
        private HttpResponseMessage? _response;

        public Exchange(ProviderPool.Lease lease, Uri uri, string method, IReadOnlyList<KeyValuePair<string, string>> headers, ReadOnlyMemory<byte>? body)
        {
            _lease = lease;
            _request = new HttpRequestMessage(new HttpMethod(method), uri)
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact,
                Content = Content(body?.ToArray(), headers),
            };
            _request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            foreach (KeyValuePair<string, string> header in headers.Where(static header => !IsContentType(header.Key)))
            {
                _request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        /// <summary>Sends the request and returns the status, the headers and the body as it arrives.</summary>
        public async Task<(int Status, List<KeyValuePair<string, string>> Headers, Stream Body)> SendAsync(CancellationToken cancellationToken)
        {
            _response = await _lease.Invoker.SendAsync(_request, cancellationToken).ConfigureAwait(false);
            Stream body = await _response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return ((int)_response.StatusCode, Given(_response), body);
        }

        public void Dispose()
        {
            _response?.Dispose();
            _request.Dispose();
            _lease.Dispose();
        }
    }
}
