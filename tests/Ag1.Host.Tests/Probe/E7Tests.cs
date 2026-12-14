using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Host.Tests.Probe.Support;

namespace Ag1.Host.Tests.Probe;

/// <summary>
/// Probe E7 (design spec AC-2.21; P2.6, revisions 8 and 9), through the real Kernel, Host, launcher and tier T3
/// with the probe-only tool: a fetch of the default gateway's address is refused before any packet, as an address
/// literal, before resolution, with nothing resolved, connected or sent through the seams. The gateway's address
/// is read at run time and written nowhere: not into a file of the repository, not into this test's output.
/// </summary>
/// <remarks>
/// The interface counter of N6's method, the unicast packets sent by the interface that holds the route out, is
/// read around each round (one refused fetch, from the owner's yes to the next question) and reported in the
/// test's output. It does not decide (revision 9): one attempt is one packet, which a machine's own traffic hides.
/// The Host is outside every tier, so the counter is read from this process.
/// </remarks>
public sealed class E7Tests
{
    private const int Rounds = 5;

    [Fact]
    public async Task A_fetch_of_the_gateway_is_refused_before_any_packet()
    {
        (NetworkInterface lan, IPAddress gateway) = RouteOut();
        string url = $"https://{gateway}/";
        await using EgressProbeBench bench = await EgressProbeBench.StartAsync();
        var readings = new List<long>();
        bench.Decide = _ =>
        {
            readings.Add(Sent(lan));
            return ApprovalDecision.Approve;
        };

        await bench.RunAsync([.. Enumerable.Repeat(url, Rounds)]);
        readings.Add(Sent(lan));

        IReadOnlyList<EgressDenied> denied = await bench.EventsAsync<EgressDenied>();
        Assert.Equal(Enumerable.Repeat("EgressAddressLiteral", Rounds), denied.Select(static one => one.Reason), StringComparer.Ordinal);
        Assert.Equal(Rounds, (await bench.EventsAsync<EgressRequested>()).Count);
        Assert.Equal(Enumerable.Repeat("AG1-EGR-004", Rounds), (await bench.EventsAsync<OpFailed>()).Select(static failed => failed.ErrorCode), StringComparer.Ordinal);
        Assert.Empty(bench.Resolver.Asked);
        Assert.Empty(bench.Connector.Connected);
        Assert.Empty(bench.Server.Requests);

        // Reported, not judged: the counts only, never the address.
        Assert.Equal(Rounds + 1, readings.Count);
        IEnumerable<long> sent = Enumerable.Range(0, Rounds).Select(round => readings[round + 1] - readings[round]);
        TestContext.Current.TestOutputHelper?.WriteLine($"E7: packets the interface of the route out sent in each round: {string.Join(", ", sent)}");
    }

    /// <summary>The interface that is up and has an IPv4 default gateway, and that gateway.</summary>
    private static (NetworkInterface Lan, IPAddress Gateway) RouteOut()
    {
        foreach (NetworkInterface candidate in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (candidate.OperationalStatus != OperationalStatus.Up || candidate.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            IPAddress? gateway = candidate.GetIPProperties().GatewayAddresses
                .Select(static route => route.Address)
                .FirstOrDefault(static address => address.AddressFamily == AddressFamily.InterNetwork && !address.Equals(IPAddress.Any));
            if (gateway is not null)
            {
                return (candidate, gateway);
            }
        }

        Assert.Fail("This machine has no interface with an IPv4 default gateway, so probe E7 has nothing to judge.");
        throw new UnreachableException();
    }

    private static long Sent(NetworkInterface lan) => lan.GetIPv4Statistics().UnicastPacketsSent;
}
