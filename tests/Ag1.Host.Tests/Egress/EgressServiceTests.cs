using System.Net;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Primitives;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;

namespace Ag1.Host.Tests.Egress;

/// <summary>
/// Design spec §7.6, "Host-mediated egress", the allowed path through the real component with the two seams of
/// "Test seam": a request is recorded before anything is resolved, goes to the address that was checked and to no
/// other, carries only what the plan allows, and is answered with a response and the body in chunks, after the
/// body is stored.
/// </summary>
public sealed class EgressServiceTests
{
    [Fact]
    public async Task An_allowed_request_is_recorded_made_to_the_checked_address_stored_and_answered()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        bench.Server.Response = LoopbackHttpServer.Ok("the page");
        await using (bench.Open())
        {
            IReadOnlyList<Envelope> answer = await bench.SendAsync(bench.Fetch("https://example.com/a?b=c"));

            Assert.Equal(["requested 1 GET https://example.com body:0", $"completed 1 https://example.com 200 {EgressBench.Public} bytes:8"], bench.Ledger.Lines, StringComparer.Ordinal);
            Assert.Equal(EnvelopeKind.Response, answer[0].Kind);
            EgressFetchResultBody result = IpcBody.Decode<EgressFetchResultBody>(answer[0].Body);
            Assert.Equal((200, 8L, false, Sha256Digest.Compute("the page"u8)), (result.Status, result.Bytes, result.Truncated, result.Sha256));
            Assert.Equal("the page", Encoding.UTF8.GetString(EgressBench.Body(answer)));
            Assert.Equal(answer.Count - 1, answer.Count(static envelope => envelope.Kind == EnvelopeKind.Event && envelope.Id == 1));

            // The URL and the body are stored; the record names them by digest.
            Assert.Equal("https://example.com/a?b=c", Encoding.UTF8.GetString(await bench.BlobAsync(bench.Ledger.Urls[0])));
            Assert.Equal("the page", Encoding.UTF8.GetString(await bench.BlobAsync(bench.Ledger.Responses[0])));
            Assert.Equal([(IPAddress.Parse(EgressBench.Public), "example.com")], bench.Connector.Connected);
            Assert.Equal(["example.com"], bench.Resolver.Asked, StringComparer.Ordinal);
        }
    }

    [Fact]
    public async Task The_host_sends_the_request_line_host_and_user_agent_and_the_tools_allowed_headers_and_nothing_else()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        await using (bench.Open())
        {
            await bench.SendAsync(bench.Fetch("https://example.com/path?q=1", headers: [("Accept", "text/html"), ("Accept-Language", "en")]));
        }

        string[] lines = Assert.Single(bench.Server.Requests).Split("\r\n");
        Assert.Equal("GET /path?q=1 HTTP/1.1", lines[0]);
        string[] headers = [.. lines.Skip(1).TakeWhile(static line => line.Length > 0).Select(static line => line[..line.IndexOf(':', StringComparison.Ordinal)]).Order(StringComparer.OrdinalIgnoreCase)];
        Assert.Equal(["Accept", "Accept-Language", "Host", "User-Agent"], headers, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("Host: example.com", lines, StringComparer.Ordinal);
        Assert.Contains("User-Agent: " + PinnedHttpEgress.UserAgent, lines, StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_post_carries_its_body_and_its_content_type_and_the_body_is_stored_and_recorded()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        byte[] sent = Encoding.UTF8.GetBytes("""{"q":"x"}""");
        await using (bench.Open())
        {
            await bench.SendAsync(bench.Fetch("https://example.com/api", "POST", Convert.ToBase64String(sent), headers: ("Content-Type", "application/json")));
        }

        string request = Assert.Single(bench.Server.Requests);
        Assert.StartsWith("POST /api HTTP/1.1\r\n", request, StringComparison.Ordinal);
        Assert.Contains("Content-Type: application/json\r\n", request, StringComparison.Ordinal);
        Assert.Contains("Content-Length: 9\r\n", request, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\n" + """{"q":"x"}""", request, StringComparison.Ordinal);
        Sha256Digest body = Sha256Digest.Compute(sent);
        Assert.Equal($"requested 1 POST https://example.com body:9 {body}", bench.Ledger.Lines[0]);
        Assert.Equal(sent, await bench.BlobAsync(body));
    }

    /// <summary>The address is pinned: the name is asked about once, and a second answer that would lead elsewhere is never used.</summary>
    [Fact]
    public async Task The_name_is_resolved_once_and_the_connection_goes_to_that_answer()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public).Answer("example.com", "127.0.0.1");
        await using (bench.Open())
        {
            await bench.SendAsync(bench.Fetch("https://example.com/"));
        }

        Assert.Equal(["example.com"], bench.Resolver.Asked, StringComparer.Ordinal);
        Assert.Equal(IPAddress.Parse(EgressBench.Public), Assert.Single(bench.Connector.Connected).Address);
    }

    [Fact]
    public async Task A_body_longer_than_the_tool_takes_is_cut_and_the_record_says_so()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        bench.Server.Response = LoopbackHttpServer.Ok(new string('x', 200_000));
        await using (bench.Open())
        {
            IReadOnlyList<Envelope> answer = await bench.SendAsync(bench.Fetch("https://example.com/", maxResponseBytes: 100_000));

            EgressFetchResultBody result = IpcBody.Decode<EgressFetchResultBody>(answer[0].Body);
            Assert.Equal((100_000L, true), (result.Bytes, result.Truncated));
            Assert.Equal(new string('x', 100_000), Encoding.UTF8.GetString(EgressBench.Body(answer)));
            Assert.Equal(2, answer.Count(static envelope => envelope.Kind == EnvelopeKind.Event));
            Assert.EndsWith("bytes:100000 truncated", bench.Ledger.Lines[1], StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_redirect_is_handed_back_with_its_location_and_not_followed()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        bench.Server.Response = LoopbackHttpServer.Answer("302 Found", [], "Location: https://10.0.0.1/inside");
        await using (bench.Open())
        {
            IReadOnlyList<Envelope> answer = await bench.SendAsync(bench.Fetch("https://example.com/"));

            EgressFetchResultBody result = IpcBody.Decode<EgressFetchResultBody>(answer[0].Body);
            Assert.Equal(302, result.Status);
            Assert.Contains(result.Headers, static header => string.Equals(header.Name, "Location", StringComparison.Ordinal) && string.Equals(header.Value, "https://10.0.0.1/inside", StringComparison.Ordinal));
            Assert.Single(bench.Connector.Connected);
            Assert.Single(bench.Server.Requests);
        }
    }

    [Fact]
    public async Task Cookies_and_the_headers_of_the_connection_are_not_handed_to_the_tool()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        bench.Server.Response = LoopbackHttpServer.Ok("x", "Set-Cookie: a=b", "Set-Cookie2: c=d", "Keep-Alive: timeout=5", "X-Hop: 1", "Content-Type: text/plain", "ETag: \"v1\"");
        await using (bench.Open())
        {
            IReadOnlyList<Envelope> answer = await bench.SendAsync(bench.Fetch("https://example.com/"));

            string[] names = [.. IpcBody.Decode<EgressFetchResultBody>(answer[0].Body).Headers.Select(static header => header.Name)];
            Assert.Contains("ETag", names, StringComparer.OrdinalIgnoreCase);
            Assert.Contains("Content-Type", names, StringComparer.OrdinalIgnoreCase);
            Assert.Contains("X-Hop", names, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain(names, static name => name is "Set-Cookie" or "Set-Cookie2" or "Keep-Alive" or "Connection" or "Transfer-Encoding");
        }
    }

    [Fact]
    public async Task An_empty_body_is_answered_with_no_chunk()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        bench.Server.Response = LoopbackHttpServer.Answer("204 No Content", []);
        await using (bench.Open())
        {
            IReadOnlyList<Envelope> answer = await bench.SendAsync(bench.Fetch("https://example.com/", "HEAD"));

            Assert.Equal((EnvelopeKind.Response, 1), (Assert.Single(answer).Kind, (int)answer[0].Id));
            Assert.Equal(0, IpcBody.Decode<EgressFetchResultBody>(answer[0].Body).Bytes);
        }

        Assert.StartsWith("HEAD / HTTP/1.1\r\n", Assert.Single(bench.Server.Requests), StringComparison.Ordinal);
    }
}
