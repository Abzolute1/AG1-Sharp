using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Mcp.Transport;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Client;

/// <summary>
/// The MCP client of P7.4 contract 1 over one connection (plan revision 106, design notes C5; audit 2026-12-02 T3,
/// T4, T10). One operation runs at a time, each with the next request id, its own meter and its own time limits on the given clock.
/// A server's request is answered with <c>-32601</c>. A notification is counted apart from the operation's messages: a progress
/// notification for the call starts its idle limit again, within its maximum, and a changed tool list is noted for the caller to
/// list again. A JSON-RPC error is the server's answer: a call returns it, anything else fails with its code alone, and the
/// connection stays sound. Any other failure leaves the client broken: every later operation fails before anything is sent.
/// </summary>
public sealed class McpClient
{
    private readonly IMcpTransport _transport;
    private readonly TimeProvider _time;
    private readonly string _version;
    private readonly IReadOnlyList<string> _accepted;
    private long _lastId;
    private long _lastToken;
    private int _busy;
    private int _listChanged;

    /// <summary>A client over <paramref name="transport"/>, timed by <paramref name="time"/>, naming itself <paramref name="version"/>.</summary>
    /// <param name="transport">How the server is reached.</param>
    /// <param name="time">The clock every limit is measured on.</param>
    /// <param name="version">The client's version in <c>initialize</c>.</param>
    /// <param name="accepted">The revisions taken from the server; the stdio set when null.</param>
    public McpClient(IMcpTransport transport, TimeProvider time, string version, IReadOnlyList<string>? accepted = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentException.ThrowIfNullOrEmpty(version);
        _transport = transport;
        _time = time;
        _version = version;
        _accepted = accepted ?? McpProtocol.StdioRevisions;
    }

    /// <summary>Whether a failure has ended the connection.</summary>
    public bool IsBroken { get; private set; }

    /// <summary>The revision the handshake agreed, or null before it.</summary>
    public string? Revision { get; private set; }

    /// <summary>Whether the server said its tools changed since this was last taken; taking it clears it.</summary>
    public bool TakeListChanged() => Interlocked.Exchange(ref _listChanged, 0) == 1;

    /// <summary>
    /// The handshake: <c>initialize</c> offering the newest revision, a result naming one of those accepted, then
    /// <c>notifications/initialized</c>, within <paramref name="limit"/>, 30 s when none is given. A server just launched is
    /// given more (plan revision 108, design notes C7).
    /// </summary>
    public Task<McpServerInfo> InitializeAsync(CancellationToken cancellationToken, TimeSpan? limit = null) =>
        RunAsync(McpCallTiming.Fixed(limit ?? McpLimits.ListTimeout), async (operation, token) =>
        {
            McpResponse response = await operation.ExchangeAsync(McpProtocol.Initialize, McpHandshake.InitializeParams(_version), null, token).ConfigureAwait(false);
            McpServerInfo server = McpHandshake.ReadInitializeResult(response.Result!.Value, _accepted);
            Revision = server.Revision;
            if (_transport is McpHttpTransport http)
            {
                http.Revision = server.Revision;
            }

            await _transport.SendAsync(McpWriter.Notification(McpProtocol.Initialized, []), token).ConfigureAwait(false);
            return server;
        }, cancellationToken);

    /// <summary>Every page of <c>tools/list</c>, as one operation; a change the server announced before is taken as seen.</summary>
    public Task<IReadOnlyList<McpToolDefinition>> ListToolsAsync(CancellationToken cancellationToken) =>
        RunAsync<IReadOnlyList<McpToolDefinition>>(McpCallTiming.Fixed(McpLimits.ListTimeout), async (operation, token) =>
        {
            _ = TakeListChanged();
            var catalog = new McpCatalogReader();
            string? cursor = null;
            do
            {
                McpResponse page = await operation.ExchangeAsync(McpProtocol.ToolsList, cursor is null ? [] : Json(writer => writer.WriteString("cursor", cursor)), null, token).ConfigureAwait(false);
                cursor = catalog.Read(page.Result!.Value);
            }
            while (cursor is not null);

            return catalog.Tools;
        }, cancellationToken);

    /// <summary>Calls <paramref name="tool"/> once with <paramref name="arguments"/>, a JSON object, within <paramref name="timing"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The timing is not one <see cref="McpCallTiming.Refusal"/> takes.</exception>
    public Task<McpCallResult> CallToolAsync(string tool, ReadOnlyMemory<byte> arguments, McpCallTiming? timing, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(tool);
        McpCallTiming limits = timing ?? McpCallTiming.Default;
        if (limits.Refusal() is { } refusal)
        {
            throw new ArgumentOutOfRangeException(nameof(timing), limits, refusal);
        }

        McpJsonScan.Check(arguments.Span);
        string progress = "ag1s-" + Interlocked.Increment(ref _lastToken).ToString(CultureInfo.InvariantCulture);
        byte[] parameters = Json(writer =>
        {
            writer.WriteString("name", tool);
            writer.WritePropertyName("arguments");
            writer.WriteRawValue(arguments.Span, skipInputValidation: true);
            writer.WriteStartObject("_meta");
            writer.WriteString("progressToken", progress);
            writer.WriteEndObject();
        });
        return RunAsync(limits, async (operation, token) =>
        {
            McpResponse response = await operation.ExchangeAsync(McpProtocol.ToolsCall, parameters, progress, token, answerErrors: true).ConfigureAwait(false);
            if (response.Error is { } error)
            {
                return new McpCallResult(default, IsError: true, operation.LastResponse, error);
            }

            JsonElement result = response.Result!.Value;
            if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("content", out JsonElement content) || content.ValueKind != JsonValueKind.Array)
            {
                throw new McpException(ErrorCodes.McpMalformed, "The MCP server's call result holds no content array.");
            }

            bool isError = false;
            if (result.TryGetProperty("isError", out JsonElement flag))
            {
                isError = flag.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => throw new McpException(ErrorCodes.McpMalformed, "The MCP server's call result has an isError that is not a boolean."),
                };
            }

            return new McpCallResult(result, isError, operation.LastResponse);
        }, cancellationToken);
    }

    /// <summary>A liveness check.</summary>
    public Task PingAsync(CancellationToken cancellationToken) =>
        RunAsync(McpCallTiming.Fixed(McpLimits.ListTimeout), static (operation, token) => operation.ExchangeAsync(McpProtocol.Ping, [], null, token), cancellationToken);

    private async Task<T> RunAsync<T>(McpCallTiming timing, Func<Operation, CancellationToken, Task<T>> body, CancellationToken cancellationToken)
    {
        if (IsBroken)
        {
            throw new McpException(ErrorCodes.McpConnectionLost, "The MCP connection was ended by an earlier failure; it is not reopened.");
        }

        if (Interlocked.Exchange(ref _busy, 1) == 1)
        {
            throw new InvalidOperationException("An MCP operation is already running on this connection.");
        }

        using var idle = new CancellationTokenSource(timing.Idle, _time);
        using var max = new CancellationTokenSource(timing.Max, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, idle.Token, max.Token);
        var operation = new Operation(this, () => idle.CancelAfter(timing.Idle));
        try
        {
            return await body(operation, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException timedOut) when ((idle.IsCancellationRequested || max.IsCancellationRequested) && !cancellationToken.IsCancellationRequested)
        {
            IsBroken = true;
            await CancelAsync(operation.LastId, cancellationToken).ConfigureAwait(false);
            string why = max.IsCancellationRequested
                ? string.Create(CultureInfo.InvariantCulture, $"The MCP server did not answer within {timing.Max.TotalSeconds:0.###} s.")
                : string.Create(CultureInfo.InvariantCulture, $"The MCP server sent nothing of the call for {timing.Idle.TotalSeconds:0.###} s.");
            throw new McpException(ErrorCodes.McpTimedOut, why, timedOut);
        }
        catch (McpException answered) when (answered.Code == ErrorCodes.McpServerError)
        {
            // The server answered with an error: the stream is where it should be.
            throw;
        }
        catch (IOException failed)
        {
            IsBroken = true;
            throw new McpException(ErrorCodes.McpConnectionLost, "The MCP connection broke.", failed);
        }
        catch
        {
            // A failure leaves the stream in a state nothing can trust.
            IsBroken = true;
            throw;
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    private async Task CancelAsync(long requestId, CancellationToken cancellationToken)
    {
        try
        {
            await _transport.SendAsync(McpWriter.Notification(McpProtocol.Cancelled, Json(writer =>
            {
                writer.WriteNumber("requestId", requestId);
                writer.WriteString("reason", "timeout");
            })), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is IOException or OperationCanceledException or ObjectDisposedException or McpException)
        {
            // At best effort: the operation has failed already, and the connection is broken either way.
        }
    }

    private static byte[] Json(Action<Utf8JsonWriter> members)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            members(writer);
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>One operation's exchanges: the next ids, one meter, its idle limit's restart, and the last response's bytes.</summary>
    private sealed class Operation(McpClient client, Action progressed)
    {
        private readonly McpOperationMeter _meter = new();

        public long LastId { get; private set; }

        public ReadOnlyMemory<byte> LastResponse { get; private set; }

        public async Task<McpResponse> ExchangeAsync(string method, byte[] parameters, string? progress, CancellationToken cancellationToken, bool answerErrors = false)
        {
            LastId = Interlocked.Increment(ref client._lastId);
            McpId id = McpId.Of(LastId);
            await client._transport.SendAsync(McpWriter.Request(id, method, parameters), cancellationToken).ConfigureAwait(false);
            while (true)
            {
                byte[] bytes = await client._transport.ReceiveAsync(cancellationToken).ConfigureAwait(false)
                    ?? throw new McpException(ErrorCodes.McpConnectionLost, "The MCP server's output ended.");
                McpMessage message = McpMessage.Parse(bytes);
                if (message is McpNotification notification)
                {
                    _meter.CountNotification(bytes.Length);
                    Notice(notification, progress);
                    continue;
                }

                _meter.Count(bytes.Length);
                switch (message)
                {
                    case McpRequest asked:
                        await client._transport.SendAsync(McpWriter.MethodNotFound(asked.Id), cancellationToken).ConfigureAwait(false);
                        break;
                    case McpResponse { Error: { } error } answer when answer.Id == id:
                        LastResponse = bytes;
                        return answerErrors
                            ? answer
                            : throw new McpException(ErrorCodes.McpServerError, string.Create(CultureInfo.InvariantCulture, $"The MCP server answered {method} with error {error.Code}."));
                    case McpResponse answer when answer.Id == id:
                        LastResponse = bytes;
                        return answer;
                    default:
                        throw new McpException(ErrorCodes.McpMalformed, "The MCP server answered a request that was not asked.");
                }
            }
        }

        private void Notice(McpNotification notification, string? progress)
        {
            if (string.Equals(notification.Method, McpProtocol.ToolsListChanged, StringComparison.Ordinal))
            {
                Volatile.Write(ref client._listChanged, 1);
            }
            else if (progress is not null && string.Equals(notification.Method, McpProtocol.Progress, StringComparison.Ordinal)
                && notification.Params is { ValueKind: JsonValueKind.Object } given && given.TryGetProperty("progressToken", out JsonElement token)
                && token.ValueKind == JsonValueKind.String && token.ValueEquals(progress))
            {
                progressed();
            }
        }
    }
}
