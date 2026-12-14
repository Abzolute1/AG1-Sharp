using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Ag1.Probe.Tests.Support;

namespace Ag1.Probe.Tests.Run;

/// <summary>
/// N4's knocker (contract 9, revision 18): Windows lets a loopback socket connect to itself, which is no knock; the
/// port lies below the dynamic range and is a new one each time; a knock that gets through is recorded with its two
/// ends and the row the probe was at.
/// </summary>
public sealed class KnockerTests
{
    [Fact]
    public void A_socket_that_connects_to_itself_on_the_loopback_address_is_no_knock()
    {
        int port = HostServices.KnockPort();
        var end = new IPEndPoint(IPAddress.Loopback, port);
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(end);

        // Measured on 26200 (revision 18): nothing listens there, and still the connect succeeds, to the socket itself.
        socket.Connect(end);

        Assert.Equal(end, socket.RemoteEndPoint);
        Assert.True(Knocker.IsSelfConnection(socket.LocalEndPoint, socket.RemoteEndPoint));
        Assert.False(Knocker.IsSelfConnection(new IPEndPoint(IPAddress.Loopback, port + 1), end));
        Assert.False(Knocker.IsSelfConnection(null, end));
    }

    [Fact]
    public void Each_knock_port_lies_below_the_dynamic_range_is_free_and_is_new()
    {
        int first = HostServices.KnockPort();
        int second = HostServices.KnockPort();

        Assert.InRange(first, 1_024, HostServices.HighestStaticPort);
        Assert.InRange(second, 1_024, HostServices.HighestStaticPort);
        Assert.NotEqual(first, second);
        Assert.DoesNotContain(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners(), listener => listener.Port == first || listener.Port == second);
    }

    [Fact]
    public async Task A_knock_that_gets_through_is_recorded_with_its_two_ends_and_the_probes_row()
    {
        int port = HostServices.KnockPort();
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        try
        {
            await using var knocker = new Knocker(port, static () => "N4");

            using Socket accepted = await listener.AcceptSocketAsync(TestContext.Current.CancellationToken);
            await knocker.Knocked.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            Assert.Equal(1, knocker.Connections);
            Assert.Equal(0, knocker.SelfConnections);
            Assert.Equal($"{accepted.RemoteEndPoint} to {accepted.LocalEndPoint} while the probe was at N4", knocker.Knock);
        }
        finally
        {
            listener.Stop();
            listener.Dispose();
        }
    }
}
