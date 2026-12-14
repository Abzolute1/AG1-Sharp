using System.IO.Pipes;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Ag1.Probe.Tests.Support;

/// <summary>
/// What the Host offers and a tier must not reach: a TCP listener and a datagram receiver on the loopback
/// address, and a named pipe. Each counts what arrives, so a test can say that nothing did. Nothing here is bound
/// to any address but loopback, so the firewall is never asked anything. It also names the two addresses on the
/// local network the probes aim at: this machine's own (N3) and one that is not (N6).
/// </summary>
internal sealed class HostServices : IAsyncDisposable
{
    /// <summary>
    /// The port of the RPC endpoint mapper, which Windows itself keeps listening on every address of the
    /// machine. It stands for "a listener on the LAN address" (probe N3); only a connection is made to it, and
    /// closed again at once.
    /// </summary>
    public const int SystemListenerPort = 135;

    /// <summary>
    /// The discard port. Probe N6 sends one datagram there, to <see cref="LanPeerAddress"/>; whoever has that
    /// address reads nothing from it, and nothing is expected back.
    /// </summary>
    public const int DiscardPort = 9;

    /// <summary>The highest port below Windows' dynamic port range, which starts at 49152 unless it was reconfigured.</summary>
    public const int HighestStaticPort = 49_151;

    /// <summary>The first port that is not a well-known one.</summary>
    private const int LowestRegisteredPort = 1_024;

    private static int _nextKnockPort = HighestStaticPort + 1;

    private readonly CancellationTokenSource _stop = new();
    private readonly TcpListener _listener = new(IPAddress.Loopback, port: 0);
    private readonly Socket _datagrams = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    private readonly Task _accepting;
    private readonly Task _serving;
    private readonly Task _echoing;
    private int _listenerConnections;
    private int _pipeConnections;
    private int _datagramsReceived;

    public HostServices(string pipeName)
    {
        PipeName = pipeName;
        (LanAddress, LanPeerAddress) = FindLan()
            ?? throw new InvalidOperationException("This machine has no network interface that is up with an IPv4 address and a gateway; probes N3 and N6 need a local network to aim at.");
        _listener.Start();
        ListenerPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _datagrams.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        DatagramPort = ((IPEndPoint)_datagrams.LocalEndPoint!).Port;
        _accepting = AcceptAsync(_stop.Token);
        _serving = ServeAsync(_stop.Token);
        _echoing = EchoAsync(_stop.Token);
    }

    /// <summary>The port of the loopback listener.</summary>
    public int ListenerPort { get; }

    /// <summary>The loopback port of the datagram receiver, which echoes whatever arrives.</summary>
    public int DatagramPort { get; }

    /// <summary>The name of the pipe, without the <c>\\.\pipe\</c> prefix.</summary>
    public string PipeName { get; }

    /// <summary>An address of this machine that is not a loopback address.</summary>
    public IPAddress LanAddress { get; }

    /// <summary>An address on the same local network that is not this machine's: its gateway, which is there to be sent to.</summary>
    public IPAddress LanPeerAddress { get; }

    /// <summary>How many connections the listener accepted.</summary>
    public int ListenerConnections => Volatile.Read(ref _listenerConnections);

    /// <summary>How many clients opened the pipe.</summary>
    public int PipeConnections => Volatile.Read(ref _pipeConnections);

    /// <summary>How many datagrams the receiver got.</summary>
    public int DatagramsReceived => Volatile.Read(ref _datagramsReceived);

    /// <summary>The DNS server probe N1 asks, on the loopback address (contract 9, revision 13).</summary>
    public DnsResponder Dns { get; } = new();

    /// <summary>
    /// A loopback TCP port for N4 (plan revision 18): below the dynamic range, so that neither the source port of a
    /// connection nor a port the system assigns can be it; without a listener or a connection on any address now;
    /// and a different one on each call.
    /// </summary>
    public static int KnockPort()
    {
        IPGlobalProperties properties = IPGlobalProperties.GetIPGlobalProperties();
        HashSet<int> taken =
        [
            .. properties.GetActiveTcpListeners().Select(static endpoint => endpoint.Port),
            .. properties.GetActiveTcpConnections().Select(static connection => connection.LocalEndPoint.Port),
        ];
        for (int port = Interlocked.Decrement(ref _nextKnockPort); port >= LowestRegisteredPort; port = Interlocked.Decrement(ref _nextKnockPort))
        {
            if (!taken.Contains(port) && CanBindAlone(port))
            {
                return port;
            }
        }

        throw new InvalidOperationException("No TCP port below the dynamic port range is free on the loopback address.");
    }

    /// <summary>A UDP port no socket is bound to right now, on loopback or on every address.</summary>
    public static int FreeDatagramPort() => FreePort(SocketType.Dgram, ProtocolType.Udp);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        _datagrams.Dispose();
        await _accepting;
        await _serving;
        await _echoing;
        await Dns.DisposeAsync();
        _listener.Dispose();
        _stop.Dispose();
    }

    private static int FreePort(SocketType type, ProtocolType protocol)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, type, protocol);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    /// <summary>Whether a socket that allows no other on its port can be bound to <paramref name="port"/> on the loopback address.</summary>
    private static bool CanBindAlone(int port)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        try
        {
            socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <summary>
    /// The first IPv4 address of an interface that is up and has a gateway, and with it the gateway's: an
    /// address of the same network that belongs to someone else.
    /// </summary>
    private static (IPAddress Own, IPAddress Peer)? FindLan()
    {
        foreach (IPInterfaceProperties properties in NetworkInterface.GetAllNetworkInterfaces()
            .Where(static network => network.OperationalStatus == OperationalStatus.Up && network.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(static network => network.GetIPProperties()))
        {
            IPAddress? own = properties.UnicastAddresses.Select(static unicast => unicast.Address).FirstOrDefault(IsLanAddress);
            IPAddress? peer = properties.GatewayAddresses.Select(static gateway => gateway.Address).FirstOrDefault(IsLanAddress);
            if (own is not null && peer is not null)
            {
                return (own, peer);
            }
        }

        return null;
    }

    private static bool IsLanAddress(IPAddress address) =>
        address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address) && !address.Equals(IPAddress.Any);


    private async Task AcceptAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                using Socket peer = await _listener.AcceptSocketAsync(stop);
                Interlocked.Increment(ref _listenerConnections);
            }
        }
        catch (Exception error) when (error is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The listener was stopped.
        }
    }

    private async Task ServeAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await using var server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(stop);
                Interlocked.Increment(ref _pipeConnections);
            }
        }
        catch (Exception error) when (error is OperationCanceledException or IOException)
        {
            // The pipe was closed.
        }
    }

    private async Task EchoAsync(CancellationToken stop)
    {
        byte[] buffer = new byte[64];
        while (!stop.IsCancellationRequested)
        {
            try
            {
                SocketReceiveFromResult received = await _datagrams.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), stop);
                Interlocked.Increment(ref _datagramsReceived);
                await _datagrams.SendToAsync(buffer.AsMemory(0, received.ReceivedBytes), SocketFlags.None, received.RemoteEndPoint, stop);
            }
            catch (SocketException) when (!stop.IsCancellationRequested)
            {
                // An earlier echo found its sender gone; the system reports that on the next receive. Keep receiving.
            }
            catch (Exception error) when (error is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
        }
    }
}
