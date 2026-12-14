using System.Globalization;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Transport;

/// <summary>
/// The Streamable HTTP transport of P7.4 contract 2 (plan revision 108, design notes C7; audit 2026-12-02 T13):
/// each message the client sends is one <c>POST</c> through the egress, within the endpoint's own public origin, https only. The
/// answer's messages, one as JSON or several as an event stream, are received in order; the server's session id is kept and sent
/// back, with the negotiated revision, on every later request. An event stream that ends before the client has its answer is
/// resumed with a <c>GET</c> naming its last event id, at most three times; <see cref="EndAsync"/> ends the server's session.
/// </summary>
public sealed class McpHttpTransport : IMcpTransport
{
    /// <summary>How many times one stream is resumed.</summary>
    public const int MaxResumptions = 3;

    private const string SessionHeader = "Mcp-Session-Id";
    private static readonly TimeSpan MaxRetryWait = TimeSpan.FromSeconds(5);

    private readonly IEgressClient _egress;
    private readonly Uri _endpoint;
    private readonly IReadOnlyList<SecretHeader> _secretHeaders;
    private readonly EgressScope _scope;
    private readonly TimeProvider _time;
    private readonly Queue<byte[]> _received = new();
    private string? _session;
    private string? _resumeFrom;
    private int? _retryMs;
    private int _resumed;

    /// <summary>A transport to <paramref name="endpoint"/> through <paramref name="egress"/>, with headers the vault supplies.</summary>
    /// <exception cref="McpException">The endpoint is not https, or carries user information or a fragment.</exception>
    public McpHttpTransport(IEgressClient egress, Uri endpoint, IReadOnlyList<SecretHeader> secretHeaders, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(egress);
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(secretHeaders);
        if (EndpointRefusal(endpoint) is { } refusal)
        {
            throw new McpException(ErrorCodes.McpEndpointRefused, refusal);
        }

        _egress = egress;
        _endpoint = endpoint;
        _secretHeaders = secretHeaders;
        _time = time ?? TimeProvider.System;
        _scope = new EgressScope([endpoint.GetLeftPart(UriPartial.Authority)], Local: false);
    }

    /// <summary>The revision sent in <c>MCP-Protocol-Version</c>: the one offered until the handshake agrees one.</summary>
    public string Revision { get; set; } = McpProtocol.Revision;

    /// <summary>The server's session id, or null while it gave none.</summary>
    public string? Session => _session;

    /// <summary>Whether the server answered 404 to the session it gave: it ended it, and a new one begins with a new handshake.</summary>
    public bool SessionEnded { get; private set; }

    /// <summary>Why <paramref name="endpoint"/> cannot be an MCP server's, or null when it can: https, no user information, no fragment.</summary>
    public static string? EndpointRefusal(Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!endpoint.IsAbsoluteUri || !string.Equals(endpoint.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal))
        {
            return "An MCP server over HTTP must be reached by https.";
        }

        return endpoint.UserInfo.Length > 0 || endpoint.Fragment.Length > 0 ? "An MCP server's endpoint may hold no user information and no fragment." : null;
    }

    /// <inheritdoc/>
    public async ValueTask SendAsync(ReadOnlyMemory<byte> line, CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte> body = line.Length > 0 && line.Span[^1] == (byte)'\n' ? line[..^1] : line;
        List<KeyValuePair<string, string>> headers = Headers("application/json, text/event-stream", "application/json");
        await using EgressResponse response = await _egress.SendAsync(new EgressRequest("POST", _endpoint, headers, _secretHeaders, body.ToArray(), _scope), cancellationToken).ConfigureAwait(false);
        Check(response);
        Keep(response.Header(SessionHeader));
        if (response.Status == 202)
        {
            return;
        }

        _resumeFrom = null;
        _retryMs = null;
        _resumed = 0;
        string type = response.Header("Content-Type") ?? string.Empty;
        if (type.StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
        {
            _received.Enqueue(await ReadJsonAsync(response.Body, cancellationToken).ConfigureAwait(false));
        }
        else if (type.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase))
        {
            await ReadStreamAsync(response.Body, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            throw new McpException(ErrorCodes.McpMalformed, "The MCP server answered with a content type that is neither JSON nor an event stream.");
        }
    }

    /// <inheritdoc/>
    public async ValueTask<byte[]?> ReceiveAsync(CancellationToken cancellationToken)
    {
        // The client asks for more only while it waits for its answer: a stream that ended without it is resumed, if it can be.
        while (_received.Count == 0 && _resumeFrom is { } last && _resumed < MaxResumptions)
        {
            _resumed++;
            if (_retryMs is { } retry && retry > 0)
            {
                TimeSpan wait = TimeSpan.FromMilliseconds(retry);
                await Task.Delay(wait < MaxRetryWait ? wait : MaxRetryWait, _time, cancellationToken).ConfigureAwait(false);
            }

            List<KeyValuePair<string, string>> headers = Headers("text/event-stream", null);
            headers.Add(new("Last-Event-ID", last));
            await using EgressResponse response = await _egress.SendAsync(new EgressRequest("GET", _endpoint, headers, _secretHeaders, null, _scope), cancellationToken).ConfigureAwait(false);
            if (response.Status is < 200 or > 299 || !(response.Header("Content-Type") ?? string.Empty).StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase))
            {
                // 405: the server offers no stream to resume; any other refusal ends the attempt the same way.
                _resumeFrom = null;
                break;
            }

            string? before = _resumeFrom;
            await ReadStreamAsync(response.Body, cancellationToken).ConfigureAwait(false);
            if (_received.Count == 0 && string.Equals(before, _resumeFrom, StringComparison.Ordinal))
            {
                // Nothing new was sent: there is nothing further to wait for.
                _resumeFrom = null;
            }
        }

        return _received.TryDequeue(out byte[]? message) ? message : null;
    }

    /// <summary>Ends the server's session with a <c>DELETE</c>, at best effort; a server that does not allow it is left as it is.</summary>
    public async Task EndAsync(CancellationToken cancellationToken)
    {
        if (_session is null || SessionEnded)
        {
            return;
        }

        try
        {
            await using EgressResponse response = await _egress.SendAsync(new EgressRequest("DELETE", _endpoint, Headers("application/json, text/event-stream", null), _secretHeaders, null, _scope), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or IOException or OperationCanceledException)
        {
            // The session ends at the server's own time when it cannot be told.
        }
        finally
        {
            _session = null;
        }
    }

    private List<KeyValuePair<string, string>> Headers(string accept, string? contentType)
    {
        List<KeyValuePair<string, string>> headers = contentType is null ? [] : [new("Content-Type", contentType)];
        headers.Add(new("Accept", accept));
        headers.Add(new("MCP-Protocol-Version", Revision));
        if (_session is { } session)
        {
            headers.Add(new(SessionHeader, session));
        }

        return headers;
    }

    private void Check(EgressResponse response)
    {
        if (response.Status == 404 && _session is not null)
        {
            SessionEnded = true;
            throw new McpException(ErrorCodes.McpConnectionLost, "The MCP server ended its session; the next use begins a new one.");
        }

        if (response.Status is < 200 or > 299)
        {
            throw new McpException(ErrorCodes.McpHttpStatus, string.Create(CultureInfo.InvariantCulture, $"The MCP server answered with HTTP status {response.Status}."));
        }
    }

    private async Task ReadStreamAsync(Stream body, CancellationToken cancellationToken)
    {
        var reader = new McpSseReader(body);
        bool answered = false;
        foreach (byte[] message in await reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            answered |= IsResponse(message);
            _received.Enqueue(message);
        }

        // A stream that gave an answer is complete; one cut off before it is resumed from its last event, if it named one.
        _resumeFrom = answered ? null
            : reader.LastEventId is { } id && id.Length > 0 && id.All(static c => c is >= '\x21' and <= '\x7e') ? id
            : _resumeFrom;
        _retryMs = reader.RetryMs ?? _retryMs;
    }

    /// <summary>Whether <paramref name="message"/> reads as a response: an id, and a result or an error, and no method.</summary>
    private static bool IsResponse(byte[] message)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(message, new JsonDocumentOptions { MaxDepth = McpLimits.MaxDepth + 1 });
            JsonElement root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("id", out _) && !root.TryGetProperty("method", out _)
                && (root.TryGetProperty("result", out _) || root.TryGetProperty("error", out _));
        }
        catch (JsonException)
        {
            // The client refuses it when it reads it; here it is no answer.
            return false;
        }
    }

    private void Keep(string? session)
    {
        if (session is null)
        {
            return;
        }

        if (_session is not null && !string.Equals(_session, session, StringComparison.Ordinal))
        {
            throw new McpException(ErrorCodes.McpMalformed, "The MCP server changed its session id.");
        }

        _session = session;
    }

    private static async Task<byte[]> ReadJsonAsync(Stream body, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[McpLimits.MaxMessageBytes + 1];
        int total = 0;
        int read;
        while (total < buffer.Length && (read = await body.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
        }

        return total > McpLimits.MaxMessageBytes
            ? throw new McpException(ErrorCodes.McpMessageTooLarge, "The MCP server's answer is larger than 1 MiB.")
            : buffer[..total];
    }
}
