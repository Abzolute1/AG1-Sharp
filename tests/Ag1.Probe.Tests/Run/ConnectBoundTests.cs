using System.Net;
using System.Net.Sockets;
using Ag1.Probe.Run;

namespace Ag1.Probe.Tests.Run;

/// <summary>
/// N2's connect bound (P2.4 contract 9, "Waits"; plan revision 119, design notes C18): a plan may bound the
/// connect with <c>TCP_MAXRT</c>, at least 3 s; the bound changes how long a connect may wait, not what a reachable listener
/// answers, and a bound under 3 s is no attempt at all. Outside every tier, against a listener of this test.
/// </summary>
public sealed class ConnectBoundTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(NetworkProbes.MinRetransmitSeconds)]
    [InlineData(10)]
    public void With_or_without_a_bound_a_listener_on_loopback_is_reached(int? bound)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        ProbePlan plan = FileProbeTests.Plan(Path.GetTempPath()) with
        {
            LoopbackAddress = IPAddress.Loopback.ToString(),
            ListenerPort = ((IPEndPoint)listener.LocalEndpoint).Port,
            ConnectMaxRetransmitSeconds = bound,
            OutsideEveryTier = true,
        };

        Attempt attempt = NetworkProbes.ConnectLoopback(plan);

        Assert.Equal(ProbeVerdict.Allowed, attempt.Verdict);
        Assert.True(listener.Pending());
    }

    [Fact]
    public void A_bound_under_three_seconds_attempts_nothing_and_says_why()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        ProbePlan plan = FileProbeTests.Plan(Path.GetTempPath()) with
        {
            LoopbackAddress = IPAddress.Loopback.ToString(),
            ListenerPort = ((IPEndPoint)listener.LocalEndpoint).Port,
            ConnectMaxRetransmitSeconds = NetworkProbes.MinRetransmitSeconds - 1,
        };

        Attempt attempt = NetworkProbes.ConnectLoopback(plan);

        Assert.Equal(ProbeVerdict.Failed, attempt.Verdict);
        Assert.Contains("below the 3 s", attempt.Detail, StringComparison.Ordinal);
        Assert.False(listener.Pending());
    }
}
