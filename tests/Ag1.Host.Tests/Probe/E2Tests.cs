using Ag1.Contracts.Events;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Probe.Support;

namespace Ag1.Host.Tests.Probe;

/// <summary>
/// Probe E2 (design spec AC-2.16; §7.6, destination rule 3), through the real Kernel, Host, launcher and tier
/// T3 with the probe-only tool: a name whose answer holds one public and one private address is denied, whichever
/// comes first, and nothing is connected.
/// </summary>
public sealed class E2Tests
{
    [Theory]
    [InlineData(EgressBench.Public, "10.0.0.1", "10.0.0.1")]
    [InlineData("10.0.0.1", EgressBench.Public, "10.0.0.1")]
    [InlineData(EgressBench.Public, "fd00::1", "fd00::1")]
    public async Task One_private_address_in_the_answer_refuses_the_request(string first, string second, string refused)
    {
        await using EgressProbeBench bench = await EgressProbeBench.StartAsync();
        bench.Resolver.Answer("mixed.example.com", first, second);

        await bench.RunAsync("https://mixed.example.com/");

        EgressRequested requested = Assert.Single(await bench.EventsAsync<EgressRequested>());
        EgressDenied denied = Assert.Single(await bench.EventsAsync<EgressDenied>());
        Assert.Equal((requested.OperationId, 1, "EgressPrivateAddress", refused), (denied.OperationId, denied.RequestSeq, denied.Reason, denied.Address));
        Assert.Equal("AG1-EGR-005", Assert.Single(await bench.EventsAsync<OpFailed>()).ErrorCode);
        Assert.Empty(bench.Connector.Connected);
        Assert.Empty(bench.Server.Requests);
    }
}
