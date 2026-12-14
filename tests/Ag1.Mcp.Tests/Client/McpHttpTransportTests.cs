using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Mcp.Client;
using Ag1.Mcp.Transport;
using Ag1.Mcp.Wire;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Mcp.Tests.Client;

/// <summary>
/// The Streamable HTTP transport (P7.4 contract 2; plan revision 108, design notes C7) against a scripted egress:
/// https only within the endpoint's public origin, each message one POST with its headers, an answer as JSON, as an event
/// stream or as nothing, the session kept and sent back, and the statuses that end it.
/// </summary>
public sealed class McpHttpTransportTests
{
    private static readonly Uri Endpoint = new("https://mcp.example.com/rpc");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("http://mcp.example.com/rpc")]
    [InlineData("https://user:pass@mcp.example.com/rpc")]
    [InlineData("https://mcp.example.com/rpc#part")]
    [InlineData("ftp://mcp.example.com/rpc")]
    public void An_endpoint_that_is_not_plain_https_is_refused(string endpoint)
    {
        McpException refused = Assert.Throws<McpException>(() => new McpHttpTransport(new ScriptedEgress(), new Uri(endpoint), []));

        Assert.Equal(ErrorCodes.McpEndpointRefused, refused.Code);
    }

    [Fact]
    public async Task A_message_is_one_post_with_its_headers_its_body_and_the_endpoints_own_public_origin()
    {
        var egress = new ScriptedEgress();
        egress.Answer(202);
        SecretHeader key = new("Authorization", "mcp-key", "Bearer ");
        var transport = new McpHttpTransport(egress, Endpoint, [key]);

        await transport.SendAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n"u8.ToArray(), Ct);

        EgressRequest sent = Assert.Single(egress.Requests);
        Assert.Equal(("POST", Endpoint), (sent.Method, sent.Uri));
        Assert.Equal(
            [new("Content-Type", "application/json"), new("Accept", "application/json, text/event-stream"), new KeyValuePair<string, string>("MCP-Protocol-Version", "2025-11-25")],
            sent.Headers);
        Assert.Equal([key], sent.SecretHeaders);
        Assert.Equal("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}", Encoding.UTF8.GetString(sent.Body!.Value.Span));
        Assert.Equal(["https://mcp.example.com"], sent.Scope.Origins, StringComparer.Ordinal);
        Assert.False(sent.Scope.Local);
        Assert.Null(await transport.ReceiveAsync(Ct));
    }

    [Fact]
    public async Task A_json_answer_is_one_message()
    {
        var egress = new ScriptedEgress();
        egress.Answer(200, "application/json; charset=utf-8", "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}");
        var transport = new McpHttpTransport(egress, Endpoint, []);

        await transport.SendAsync("{}\n"u8.ToArray(), Ct);

        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}"u8.ToArray(), await transport.ReceiveAsync(Ct));
        Assert.Null(await transport.ReceiveAsync(Ct));
    }

    [Fact]
    public async Task An_event_stream_gives_each_message_event_in_order_and_ignores_the_rest()
    {
        var egress = new ScriptedEgress();
        egress.Answer(200, "text/event-stream", ": a comment\nid: 7\nretry: 100\ndata: {\"a\":\ndata:1}\n\nevent: ping\ndata: {\"skipped\":true}\n\nevent: message\r\ndata: {\"b\":2}\r\n\r\nid: 8\ndata:\n\ndata: {\"c\":3}");
        egress.Answer(405);
        var transport = new McpHttpTransport(egress, Endpoint, []);

        await transport.SendAsync("{}\n"u8.ToArray(), Ct);

        Assert.Equal("{\"a\":\n1}"u8.ToArray(), await transport.ReceiveAsync(Ct));
        Assert.Equal("{\"b\":2}"u8.ToArray(), await transport.ReceiveAsync(Ct));
        Assert.Equal("{\"c\":3}"u8.ToArray(), await transport.ReceiveAsync(Ct));

        // No answer came, so the stream is resumed from its last event; a server that offers no stream to resume says 405.
        Assert.Null(await transport.ReceiveAsync(Ct));
        Assert.Equal(("GET", "8"), (egress.Requests[1].Method, egress.Requests[1].Headers.Single(static header => string.Equals(header.Key, "Last-Event-ID", StringComparison.Ordinal)).Value));
    }

    [Fact]
    public async Task One_mebibyte_is_taken_and_one_byte_more_is_too_large_as_json_or_as_an_event()
    {
        string message = Encoding.UTF8.GetString(Wire.McpJson.OfSize(McpLimits.MaxMessageBytes));
        string over = Encoding.UTF8.GetString(Wire.McpJson.OfSize(McpLimits.MaxMessageBytes + 1));
        foreach ((string type, string body, string? code) in new[]
        {
            ("application/json", message, (string?)null), ("application/json", over, "AG1-MCP-001"),
            ("text/event-stream", "data: " + message + "\n\n", null), ("text/event-stream", "data: " + over + "\n\n", "AG1-MCP-001"),
        })
        {
            var egress = new ScriptedEgress();
            egress.Answer(200, type, body);
            var transport = new McpHttpTransport(egress, Endpoint, []);
            if (code is null)
            {
                await transport.SendAsync("{}\n"u8.ToArray(), Ct);
                Assert.Equal(McpLimits.MaxMessageBytes, (await transport.ReceiveAsync(Ct))!.Length);
            }
            else
            {
                Assert.Equal(code, (await Assert.ThrowsAsync<McpException>(async () => await transport.SendAsync("{}\n"u8.ToArray(), Ct))).Code.Value);
            }
        }
    }

    [Fact]
    public async Task A_stream_past_eight_mebibytes_is_too_large()
    {
        var egress = new ScriptedEgress();
        string small = "data: {\"a\":\"" + new string('x', 1000) + "\"}\n\n";
        egress.Answer(200, "text/event-stream", string.Concat(Enumerable.Repeat(small, (int)(McpLimits.MaxOperationBytes / small.Length) + 2)));
        var transport = new McpHttpTransport(egress, Endpoint, []);

        Assert.Equal(ErrorCodes.McpOperationTooLarge, (await Assert.ThrowsAsync<McpException>(async () => await transport.SendAsync("{}\n"u8.ToArray(), Ct))).Code);
    }

    [Fact]
    public async Task The_servers_session_is_kept_sent_back_and_may_not_change()
    {
        var egress = new ScriptedEgress();
        egress.Answer(200, "application/json", "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}", ("Mcp-Session-Id", "s-1"));
        egress.Answer(202, headers: ("Mcp-Session-Id", "s-1"));
        egress.Answer(202, headers: ("Mcp-Session-Id", "s-2"));
        var transport = new McpHttpTransport(egress, Endpoint, []);

        await transport.SendAsync("{}\n"u8.ToArray(), Ct);
        await transport.SendAsync("{}\n"u8.ToArray(), Ct);

        Assert.DoesNotContain(egress.Requests[0].Headers, static header => string.Equals(header.Key, "Mcp-Session-Id", StringComparison.Ordinal));
        Assert.Contains(new KeyValuePair<string, string>("Mcp-Session-Id", "s-1"), egress.Requests[1].Headers);
        Assert.Equal(ErrorCodes.McpMalformed, (await Assert.ThrowsAsync<McpException>(async () => await transport.SendAsync("{}\n"u8.ToArray(), Ct))).Code);
    }

    [Fact]
    public async Task A_404_ends_a_session_and_is_a_status_without_one()
    {
        var withSession = new ScriptedEgress();
        withSession.Answer(202, headers: ("Mcp-Session-Id", "s"));
        withSession.Answer(404);
        var transport = new McpHttpTransport(withSession, Endpoint, []);
        await transport.SendAsync("{}\n"u8.ToArray(), Ct);
        Assert.Equal(ErrorCodes.McpConnectionLost, (await Assert.ThrowsAsync<McpException>(async () => await transport.SendAsync("{}\n"u8.ToArray(), Ct))).Code);

        var without = new ScriptedEgress();
        without.Answer(404);
        McpException status = await Assert.ThrowsAsync<McpException>(async () => await new McpHttpTransport(without, Endpoint, []).SendAsync("{}\n"u8.ToArray(), Ct));
        Assert.Equal(ErrorCodes.McpHttpStatus, status.Code);
        Assert.Contains("404", status.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(401)]
    [InlineData(302)]
    [InlineData(199)]
    public async Task A_status_outside_2xx_is_named(int code)
    {
        var egress = new ScriptedEgress();
        egress.Answer(code);

        Assert.Equal(ErrorCodes.McpHttpStatus, (await Assert.ThrowsAsync<McpException>(async () => await new McpHttpTransport(egress, Endpoint, []).SendAsync("{}\n"u8.ToArray(), Ct))).Code);
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("")]
    public async Task Another_content_type_is_malformed(string type)
    {
        var egress = new ScriptedEgress();
        egress.Answer(200, type, "<html>");

        Assert.Equal(ErrorCodes.McpMalformed, (await Assert.ThrowsAsync<McpException>(async () => await new McpHttpTransport(egress, Endpoint, []).SendAsync("{}\n"u8.ToArray(), Ct))).Code);
    }

    [Fact]
    public async Task The_client_shakes_hands_lists_and_calls_over_it_and_answers_a_servers_request_in_the_stream()
    {
        var egress = new ScriptedEgress();
        egress.Answer(200, "application/json", "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"protocolVersion\":\"2025-11-25\"}}", ("Mcp-Session-Id", "abc"));
        egress.Answer(202);
        egress.Answer(200, "text/event-stream", "data: {\"jsonrpc\":\"2.0\",\"id\":2,\"result\":{\"tools\":[{\"name\":\"t\",\"inputSchema\":{}}]}}\n\n");
        egress.Answer(200, "text/event-stream", "data: {\"jsonrpc\":\"2.0\",\"id\":\"s1\",\"method\":\"roots/list\"}\n\ndata: {\"jsonrpc\":\"2.0\",\"id\":3,\"result\":{\"content\":[]}}\n\n");
        egress.Answer(202);
        var client = new McpClient(new McpHttpTransport(egress, Endpoint, []), new FakeTimeProvider(TestClock.Start), "0.1.0");

        _ = await client.InitializeAsync(Ct);
        Assert.Equal("t", Assert.Single(await client.ListToolsAsync(Ct)).Name);
        Assert.False((await client.CallToolAsync("t", "{}"u8.ToArray(), null, Ct)).IsError);

        Assert.Equal(5, egress.Requests.Count);
        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":\"s1\",\"error\":{\"code\":-32601,\"message\":\"Method not found\"}}", Encoding.UTF8.GetString(egress.Requests[4].Body!.Value.Span));
        Assert.All(egress.Requests.Skip(1), static request => Assert.Contains(new KeyValuePair<string, string>("Mcp-Session-Id", "abc"), request.Headers));
    }

    [Fact]
    public async Task A_stream_cut_off_before_its_answer_is_resumed_from_its_last_event_and_one_that_answered_is_not()
    {
        var egress = new ScriptedEgress();
        egress.Answer(200, "text/event-stream", "id: s1-1\ndata:\n\nid: s1-2\ndata: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/progress\",\"params\":{\"progressToken\":\"ag1s-1\",\"progress\":1}}\n\n", ("Mcp-Session-Id", "abc"));
        egress.Answer(200, "text/event-stream", "id: s1-3\ndata: {\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"resumed\"}]}}\n\n");
        var client = new McpClient(new McpHttpTransport(egress, Endpoint, []), new FakeTimeProvider(TestClock.Start), "0.1.0", McpProtocol.HttpRevisions);

        McpCallResult result = await client.CallToolAsync("t", "{}"u8.ToArray(), null, Ct);

        Assert.Equal("resumed", result.Result.GetProperty("content")[0].GetProperty("text").GetString());
        EgressRequest resumed = egress.Requests[1];
        Assert.Equal("GET", resumed.Method);
        Assert.Contains(new KeyValuePair<string, string>("Last-Event-ID", "s1-2"), resumed.Headers);
        Assert.Contains(new KeyValuePair<string, string>("Mcp-Session-Id", "abc"), resumed.Headers);
        Assert.Equal(2, egress.Requests.Count);
    }

    [Fact]
    public async Task A_stream_is_resumed_at_most_three_times()
    {
        var egress = new ScriptedEgress();
        egress.Answer(200, "text/event-stream", "id: 1\ndata:\n\n");
        for (int again = 2; again <= 4; again++)
        {
            egress.Answer(200, "text/event-stream", "id: " + again.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\ndata:\n\n");
        }

        var transport = new McpHttpTransport(egress, Endpoint, []);
        await transport.SendAsync("{}\n"u8.ToArray(), Ct);

        Assert.Null(await transport.ReceiveAsync(Ct));
        Assert.Equal(1 + McpHttpTransport.MaxResumptions, egress.Requests.Count);
    }

    [Fact]
    public async Task The_negotiated_revision_is_sent_after_the_handshake_and_the_session_is_ended_with_a_delete()
    {
        var egress = new ScriptedEgress();
        egress.Answer(200, "application/json", "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"protocolVersion\":\"2025-06-18\"}}", ("Mcp-Session-Id", "abc"));
        egress.Answer(202);
        egress.Answer(200, "application/json", "{\"jsonrpc\":\"2.0\",\"id\":2,\"result\":{}}");
        egress.Answer(204);
        var transport = new McpHttpTransport(egress, Endpoint, []);
        var client = new McpClient(transport, new FakeTimeProvider(TestClock.Start), "0.1.0", McpProtocol.HttpRevisions);

        _ = await client.InitializeAsync(Ct);
        await client.PingAsync(Ct);
        await transport.EndAsync(Ct);

        Assert.Contains(new KeyValuePair<string, string>("MCP-Protocol-Version", "2025-11-25"), egress.Requests[0].Headers);
        Assert.All(egress.Requests.Skip(1), static request => Assert.Contains(new KeyValuePair<string, string>("MCP-Protocol-Version", "2025-06-18"), request.Headers));
        Assert.Equal("DELETE", egress.Requests[3].Method);
        Assert.Contains(new KeyValuePair<string, string>("Mcp-Session-Id", "abc"), egress.Requests[3].Headers);
        Assert.Null(transport.Session);
    }

    /// <summary>An egress that records each request and answers with what the test scripted, in order.</summary>
    private sealed class ScriptedEgress : IEgressClient
    {
        private readonly Queue<(int Status, string? Type, byte[] Body, (string, string)[] Headers)> _answers = new();

        public List<EgressRequest> Requests { get; } = [];

        public void Answer(int status, string? type = null, string body = "", params (string Name, string Value)[] headers) =>
            _answers.Enqueue((status, type, Encoding.UTF8.GetBytes(body), headers));

        public Task<EgressResponse> SendAsync(EgressRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            (int status, string? type, byte[] body, (string, string)[] extra) = _answers.Dequeue();
            List<KeyValuePair<string, string>> headers = [.. extra.Select(static header => new KeyValuePair<string, string>(header.Item1, header.Item2))];
            if (type is not null)
            {
                headers.Add(new("Content-Type", type));
            }

            return Task.FromResult(new EgressResponse(status, headers, new MemoryStream(body), Nothing.Exchange));
        }
    }

    /// <summary>An exchange with nothing to end, one for every scripted answer.</summary>
    private sealed class Nothing : IDisposable
    {
        public static readonly Nothing Exchange = new();

        public void Dispose()
        {
        }
    }
}
