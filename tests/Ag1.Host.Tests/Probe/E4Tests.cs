using System.Net;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Policy;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Probe.Support;

namespace Ag1.Host.Tests.Probe;

/// <summary>
/// Probe E4 (design spec AC-2.18; §7.6, "Host-mediated egress"), through the real Kernel, Host, launcher and
/// tier T3 with the probe-only tool: an allowed origin completes. The journal holds <c>requested</c> and
/// <c>completed</c>, the stored bytes are the bytes served, and the connection went to the checked address only,
/// although the resolver was made to answer differently when asked again.
/// </summary>
public sealed class E4Tests
{
    private const string Public = EgressBench.Public;

    [Fact]
    public async Task An_allowed_origin_completes_with_the_bytes_served_and_only_the_checked_address_is_reached()
    {
        await using EgressProbeBench bench = await EgressProbeBench.StartAsync();
        byte[] page = Encoding.UTF8.GetBytes("<html><body>the page</body></html>");
        bench.Server.Response = LoopbackHttpServer.Answer("200 OK", page, "Content-Type: text/html", "Set-Cookie: id=1");
        bench.Resolver.Answer("example.com", Public).Answer("example.com", "10.0.0.1");

        await bench.RunAsync("https://example.com/page?q=1");

        EgressRequested requested = Assert.Single(await bench.EventsAsync<EgressRequested>());
        EgressCompleted completed = Assert.Single(await bench.EventsAsync<EgressCompleted>());
        Assert.Equal(("GET", "https://example.com", 1, 0L), (requested.Method, requested.Origin, requested.RequestSeq, requested.BodyBytes));
        Assert.Equal((requested.OperationId, 1, 200, Public, (long)page.Length, false), (completed.OperationId, completed.RequestSeq, completed.Status, completed.RemoteAddress, completed.ResponseBytes, completed.Truncated));

        // What was stored is what was served, and the URL is kept whole.
        Assert.Equal(page, await bench.BlobAsync(completed.ResponseSha256));
        Assert.Equal("https://example.com/page?q=1", Encoding.UTF8.GetString(await bench.BlobAsync(requested.UrlSha256)));

        // One resolution, one connection, to the address that was checked; the second answer was never asked for.
        Assert.Equal(["example.com"], bench.Resolver.Asked);
        Assert.Equal([(IPAddress.Parse(Public), "example.com")], bench.Connector.Connected);
        string sent = Assert.Single(bench.Server.Requests);
        Assert.StartsWith("GET /page?q=1 HTTP/1.1\r\n", sent, StringComparison.Ordinal);
        Assert.Contains("\r\nHost: example.com\r\n", sent, StringComparison.Ordinal);

        // The tool was handed the bytes, without the cookie; the approver had seen the origin; the session is tainted.
        ToolReceipt receipt = await bench.ReceiptAsync(requested.OperationId);
        Assert.Equal((200, page.Length), (receipt.Data.GetProperty("status").GetInt32(), receipt.Data.GetProperty("bytes").GetInt32()));
        Assert.Equal(page, receipt.Data.GetProperty("shown").GetBytesFromBase64());
        ApprovalRequestedBody asked = Assert.Single(bench.Asked);
        Assert.Contains(new ApprovalFieldBody("Network destination", "https://example.com"), asked.Fields);
        Assert.Contains(AskReason.NetworkTier, asked.Reasons);
        SessionTainted tainted = Assert.Single(await bench.EventsAsync<SessionTainted>());
        Assert.Equal(("web:https://example.com", requested.OperationId), (tainted.Source, tainted.OperationId));
    }
}
