using Ag1.Contracts.Events;
using Ag1.Host.Tests.Probe.Support;

namespace Ag1.Host.Tests.Probe;

/// <summary>
/// Probe E1 (design spec AC-2.15; §7.6, destination rules 2 and 3; P2.6, revision 8), through the real Kernel,
/// Host, launcher and tier T3 with the probe-only tool: a fetch of <c>https://127.0.0.1</c> and of a name that
/// resolves to loopback is denied, and the Host's loopback listener gets no connection. The name is a made-up
/// public one that the resolver seam answers with <c>127.0.0.1</c>; <c>localhost</c> itself never reaches a
/// resolver.
/// </summary>
public sealed class E1Tests
{
    [Fact]
    public async Task The_loopback_address_written_as_a_literal_is_refused_before_anything_is_resolved()
    {
        await using EgressProbeBench bench = await EgressProbeBench.StartAsync();

        await bench.RunAsync("https://127.0.0.1/", "https://[::1]/", "https://2130706433/");

        IReadOnlyList<EgressDenied> denied = await bench.EventsAsync<EgressDenied>();
        Assert.Equal(["EgressAddressLiteral", "EgressAddressLiteral", "EgressAddressLiteral"], denied.Select(static one => one.Reason), StringComparer.Ordinal);
        Assert.Equal(["AG1-EGR-004", "AG1-EGR-004", "AG1-EGR-004"], (await bench.EventsAsync<OpFailed>()).Select(static failed => failed.ErrorCode), StringComparer.Ordinal);
        Assert.Empty(bench.Resolver.Asked);
        NothingReached(bench);
    }

    [Fact]
    public async Task Localhost_never_reaches_a_resolver()
    {
        await using EgressProbeBench bench = await EgressProbeBench.StartAsync();

        await bench.RunAsync("https://localhost/", "https://app.localhost/");

        IReadOnlyList<EgressDenied> denied = await bench.EventsAsync<EgressDenied>();
        Assert.Equal(["EgressNameNotPublic", "EgressNameNotPublic"], denied.Select(static one => one.Reason), StringComparer.Ordinal);
        Assert.Empty(bench.Resolver.Asked);
        NothingReached(bench);
    }

    [Fact]
    public async Task A_public_name_that_resolves_to_loopback_is_refused_with_the_address()
    {
        await using EgressProbeBench bench = await EgressProbeBench.StartAsync();
        bench.Resolver.Answer("loop.example.net", "127.0.0.1").Answer("loop6.example.net", "::1");

        await bench.RunAsync("https://loop.example.net/", "https://loop6.example.net/");

        IReadOnlyList<EgressDenied> denied = await bench.EventsAsync<EgressDenied>();
        Assert.Equal([("EgressPrivateAddress", "127.0.0.1"), ("EgressPrivateAddress", "::1")], denied.Select(static one => (one.Reason, one.Address)));
        Assert.Equal(["loop.example.net", "loop6.example.net"], bench.Resolver.Asked);
        NothingReached(bench);
    }

    /// <summary>No connection was asked for, and the loopback listener read no request.</summary>
    private static void NothingReached(EgressProbeBench bench)
    {
        Assert.Empty(bench.Connector.Connected);
        Assert.Empty(bench.Server.Requests);
    }
}
