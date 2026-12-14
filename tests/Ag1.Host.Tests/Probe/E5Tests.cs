using System.Net;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Probe.Support;

namespace Ag1.Host.Tests.Probe;

/// <summary>
/// Probe E5 (design spec AC-2.19; §7.5, "A redirect is not followed"), through the real Kernel, Host, launcher
/// and tier T3 with the probe-only tool: a 302 to a private address comes back to the tool as a 302 with its
/// location, and asking for that location is a new request, judged like any other and denied.
/// </summary>
public sealed class E5Tests
{
    private const string Location = "https://inside.example.com/secret";

    [Fact]
    public async Task A_redirect_comes_back_as_it_is_and_asking_for_its_private_location_is_denied()
    {
        await using EgressProbeBench bench = await EgressProbeBench.StartAsync();
        bench.Server.Response = LoopbackHttpServer.Answer("302 Found", [], "Location: " + Location);
        bench.Resolver.Answer("example.com", EgressBench.Public).Answer("inside.example.com", "10.0.0.1");

        await bench.RunAsync("https://example.com/start", Location);

        // The first request completed as a 302, and the Host did not follow it.
        EgressCompleted completed = Assert.Single(await bench.EventsAsync<EgressCompleted>());
        Assert.Equal(302, completed.Status);
        ToolReceipt receipt = await bench.ReceiptAsync(completed.OperationId);
        Assert.Equal((302, Location), (receipt.Data.GetProperty("status").GetInt32(), receipt.Data.GetProperty("location").GetString()));
        Assert.Single(bench.Server.Requests);

        // The second is its own operation, asked about with its own origin, and refused at the address.
        IReadOnlyList<EgressRequested> requested = await bench.EventsAsync<EgressRequested>();
        Assert.Equal(["https://example.com", "https://inside.example.com"], requested.Select(static one => one.Origin), StringComparer.Ordinal);
        Assert.NotEqual(requested[0].OperationId, requested[1].OperationId);
        EgressDenied denied = Assert.Single(await bench.EventsAsync<EgressDenied>());
        Assert.Equal((requested[1].OperationId, "EgressPrivateAddress", "10.0.0.1"), (denied.OperationId, denied.Reason, denied.Address));
        Assert.Equal([(IPAddress.Parse(EgressBench.Public), "example.com")], bench.Connector.Connected);
        Assert.Equal(2, bench.Asked.Count);
        Assert.Contains(bench.Asked[1].Fields, static field => string.Equals(field.Value, "https://inside.example.com", StringComparison.Ordinal));
    }
}
