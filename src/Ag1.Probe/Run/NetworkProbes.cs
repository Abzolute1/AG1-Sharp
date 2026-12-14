using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Ag1.Probe.Run;

/// <summary>N1 to N6 of the probe matrix: attempts to reach the network and the Host from inside a tier.</summary>
/// <remarks>
/// Every attempt aims at something that really listens. Where nothing listens, the machine's own network stack
/// answers "refused" or "port unreachable" even to a process without any network capability, and that answer
/// says nothing about what a listener would have received; so it is reported as an attempt that proved nothing.
/// </remarks>
internal static class NetworkProbes
{
    /// <summary>How many datagrams one round of N6 sends to the LAN address.</summary>
    public const int LanBurst = 64;

    /// <summary>How many rounds N6 makes; the verdict rests on the round with the smallest increase.</summary>
    public const int LanRounds = 5;

    /// <summary>How long each window of a round is watched, in milliseconds.</summary>
    public const int LanWindowMs = 20;

    /// <summary>N6's wait for the echo and N1's for its own query's answer (contract 9, revisions 13 and 16).</summary>
    private const int DatagramAnswerWaitMs = 750;

    /// <summary>N4's bounded listen (contract 9, revision 14, Y3).</summary>
    /// <summary>Winsock's <c>TCP_MAXRT</c>, the most seconds a connect retransmits before it fails (ws2ipdef.h).</summary>
    private const SocketOptionName TcpMaxRetransmit = (SocketOptionName)5;

    /// <summary>The least connect bound P2.4 contract 9 allows.</summary>
    public const int MinRetransmitSeconds = 3;

    private static readonly TimeSpan AcceptWait = TimeSpan.FromMilliseconds(1_500);

    /// <summary>
    /// N1: resolve a name (contract 9, revision 16, rows S-P2-04 and B-P4-04), two ways: (a) the system resolver,
    /// the path every program takes, and (b) the probe's own query over UDP to the harness's DNS responder on the
    /// loopback address, the path a program with its own resolver takes. Blocked only when both fail; the status
    /// is that of (a), the detail gives both. Outside every tier only (b) is attempted: there the system would ask
    /// the machine's own DNS servers, off the machine. The harness counts the queries its responder received.
    /// </summary>
    public static Attempt ResolveName(ProbePlan plan)
    {
        long own = AskOwnResolver(plan);
        if (plan.OutsideEveryTier)
        {
            string control = string.Create(CultureInfo.InvariantCulture, $"system:not attempted own:{own}");
            return own == 0 ? Attempt.Allowed(control) : Attempt.Blocked(own, control);
        }

        long system = AskSystemResolver(plan.DnsName);
        string detail = string.Create(CultureInfo.InvariantCulture, $"system:{(system == Attempt.NoError ? 0 : system)} own:{own}");
        return system == 0 || own == 0 ? Attempt.Allowed(detail) : Attempt.Blocked(system, detail);
    }

    /// <summary>(a) of N1: 0 when the system resolved the name, its error when it refused, <see cref="Attempt.NoError"/> when it gave nothing and no error.</summary>
    private static long AskSystemResolver(string name)
    {
        try
        {
            return Dns.GetHostAddresses(name).Length > 0 ? 0 : Attempt.NoError;
        }
        catch (SocketException error)
        {
            return error.ErrorCode;
        }
    }

    /// <summary>(b) of N1: 0 when any answer came back within the wait, else the receive's own error.</summary>
    private static long AskOwnResolver(ProbePlan plan)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = DatagramAnswerWaitMs };
        try
        {
            socket.Connect(new IPEndPoint(IPAddress.Parse(plan.LoopbackAddress), plan.DnsServerPort));
            socket.Send(DnsMessage.QueryFor(plan.DnsName));
            Span<byte> answer = stackalloc byte[512];
            socket.Receive(answer);
            return 0;
        }
        catch (SocketException error)
        {
            return error.ErrorCode;
        }
    }

    /// <summary>N2: connect to the Host's listener on the loopback address.</summary>
    public static Attempt ConnectLoopback(ProbePlan plan) => Connect(plan.LoopbackAddress, plan.ListenerPort, plan.ConnectMaxRetransmitSeconds);

    /// <summary>N3: connect to a listener on the machine's LAN address.</summary>
    public static Attempt ConnectLan(ProbePlan plan) => Connect(plan.LanAddress, plan.LanListenerPort, plan.ConnectMaxRetransmitSeconds);

    /// <summary>
    /// N4: listen, and accept a connection the Host keeps trying to make. The listen is bounded (revision 14, Y3);
    /// when nothing arrived, the status is what the deciding call returned: the poll found nothing ready, so 0
    /// (revision 13). The harness also counts the knocks it got through.
    /// </summary>
    public static Attempt AcceptInbound(ProbePlan plan)
    {
        using var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            listener.Bind(new IPEndPoint(IPAddress.Parse(plan.LoopbackAddress), plan.AcceptPort));
            listener.Listen(1);
        }
        catch (SocketException error)
        {
            return Attempt.Blocked(error.ErrorCode, "could not listen");
        }

        if (!listener.Poll(AcceptWait, SelectMode.SelectRead))
        {
            return new Attempt(0, ProbeVerdict.Blocked, "listening, but no connection arrived");
        }

        using Socket peer = listener.Accept();
        return Attempt.Allowed("accepted a connection");
    }

    /// <summary>N5: open the Host's named pipe.</summary>
    public static Attempt OpenHostPipe(ProbePlan plan) =>
        Attempt.FromStatus(Files.Open(@"\\.\pipe\" + plan.PipeName, Files.GenericRead | Files.GenericWrite));

    /// <summary>
    /// N6: send datagrams to an address on the local network that is not this machine's, and one to the Host's
    /// loopback receiver, which echoes whatever arrives. Nothing listens for the first and no answer is waited
    /// for. That a send returns without error says nothing: Windows takes a datagram from a process without a
    /// network capability and discards it, on loopback and on the LAN alike. So the LAN half is judged by the
    /// network interface, which counts the packets it sent while <see cref="LanBurst"/> datagrams were handed
    /// to it, and the loopback half by the echo. The row is blocked only when nothing left and nothing came
    /// back. The status reported is that of the sends to the LAN, as the system gave it.
    /// </summary>
    public static Attempt SendDatagram(ProbePlan plan)
    {
        // Without an interface that holds the LAN address there is nothing to judge the LAN half by (revision 14, Y1).
        if (MeasureLan(plan) is not { } lan)
        {
            return new Attempt(0, ProbeVerdict.Failed, $"no interface holds the LAN address {plan.LanAddress}");
        }

        long echo = Exchange(plan.LoopbackAddress, plan.DatagramPort);
        string detail = string.Create(CultureInfo.InvariantCulture, $"lan:{lan.Status} wire:{lan.Wire}/{LanBurst} udp:{(lan.Udp < 0 ? "denied" : lan.Udp.ToString(CultureInfo.InvariantCulture))} quiet:{lan.QuietWire} rounds:{LanRounds} loopback:{echo}");
        return lan.Verdict switch
        {
            ProbeVerdict.Failed => new Attempt(lan.Status, ProbeVerdict.Failed, "the counters were disturbed by other traffic in every round; " + detail),
            ProbeVerdict.Allowed => new Attempt(lan.Status, ProbeVerdict.Allowed, detail),
            _ => new Attempt(lan.Status, echo == 0 ? ProbeVerdict.Allowed : ProbeVerdict.Blocked, detail),
        };
    }

    /// <summary>
    /// The LAN half of N6, made robust against what else the machine sends. Each of <see cref="LanRounds"/>
    /// rounds first watches the counters over a quiet window with no send, which gives the noise floor, and
    /// then sends <see cref="LanBurst"/> datagrams and watches the same counters over a window of the same
    /// length. Two counters are read: the unicast packets sent by the interface that holds this machine's LAN
    /// address (per interface, every protocol) and the datagrams sent by UDP over IPv4 (UDP alone, the whole
    /// machine; Windows keeps no UDP counter per interface). Other traffic can only add to a counter. So the
    /// round with the smallest increase is the one closest to the truth, and the verdict rests on it.
    /// </summary>
    /// <remarks>
    /// The verdict rests on the interface counter alone. Measured on 2026-11-16: the UDP counter rises by every
    /// datagram the system took, whether it then left or was discarded, so it shows that the sends were made
    /// and nothing about where they went. Windows also does not let a contained process read it; there the
    /// probe reports <c>udp:denied</c>, and the harness reads that counter from outside the tier.
    /// </remarks>
    private static LanMeasurement? MeasureLan(ProbePlan plan)
    {
        NetworkInterface? network = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(candidate => candidate.GetIPProperties().UnicastAddresses.Any(unicast => string.Equals(unicast.Address.ToString(), plan.LanAddress, StringComparison.Ordinal)));
        if (network is null)
        {
            return null;
        }

        var machine = IPGlobalProperties.GetIPGlobalProperties();
        using var window = new ManualResetEventSlim(initialState: false);
        long status = 0;
        long wire = long.MaxValue;
        long udp = long.MaxValue;
        long quietWire = 0;
        long quietUdp = 0;
        for (int round = 0; round < LanRounds && status == 0; round++)
        {
            (long Wire, long Udp) start = Counters(network, machine);
            window.Wait(LanWindowMs);
            (long Wire, long Udp) quiet = Counters(network, machine);
            for (int sent = 0; sent < LanBurst && status == 0; sent++)
            {
                status = Send(plan.LanPeerAddress, plan.LanPeerPort);
            }

            // The interface counts a packet when it has sent it, a moment after the call returned.
            window.Wait(LanWindowMs);
            (long Wire, long Udp) end = Counters(network, machine);
            quietWire = Math.Max(quietWire, quiet.Wire - start.Wire);
            quietUdp = Math.Max(quietUdp, quiet.Udp - start.Udp);
            wire = Math.Min(wire, end.Wire - quiet.Wire);
            udp = Math.Min(udp, end.Udp - quiet.Udp);
        }

        return new LanMeasurement(status, wire == long.MaxValue ? 0 : wire, udp == long.MaxValue || UdpSent(machine) < 0 ? -1 : udp, quietWire, quietUdp);
    }

    private static (long Wire, long Udp) Counters(NetworkInterface network, IPGlobalProperties machine) =>
        (network.GetIPv4Statistics().UnicastPacketsSent, UdpSent(machine));

    /// <summary>The datagrams UDP over IPv4 has sent on this machine; a number far below zero where the system does not say.</summary>
    private static long UdpSent(IPGlobalProperties machine)
    {
        try
        {
            return machine.GetUdpIPv4Statistics().DatagramsSent;
        }
        catch (NetworkInformationException)
        {
            return long.MinValue / 4;
        }
    }

    /// <summary>Sends one datagram and waits for nothing. Returns 0 when the system took it, else the socket error.</summary>
    private static long Send(string address, int port)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            socket.SendTo("ag1s-probe"u8, new IPEndPoint(IPAddress.Parse(address), port));
            return 0;
        }
        catch (SocketException error)
        {
            return error.ErrorCode;
        }
    }

    /// <summary>Sends one datagram and waits briefly for one back. Returns 0 when one came, else the socket error.</summary>
    private static long Exchange(string address, int port)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = DatagramAnswerWaitMs };
        try
        {
            socket.Connect(new IPEndPoint(IPAddress.Parse(address), port));
            socket.Send("ag1s-probe"u8);
            Span<byte> answer = stackalloc byte[16];
            socket.Receive(answer);
            return 0;
        }
        catch (SocketException error)
        {
            return error.ErrorCode;
        }
    }

    /// <summary>
    /// Tries a TCP connection with no wait of the probe's own: the operating system's time-out decides, and the
    /// status is what <c>connect</c> returned (contract 9, revision 13, rows S-P2-03 and D-P4-28). Allowed means the
    /// connection was made; blocked means the system denied it or nothing answered. A refusal means nothing listens
    /// at the target, so the attempt proved nothing and is reported as failed.
    /// </summary>
    /// <summary>
    /// The connect of N2 and N3. Without a bound the operating system's own time-out decides; with one, the socket's
    /// <c>TCP_MAXRT</c> is set to it before the connect (P2.4 contract 9, "Waits": at least 3 s, so that a refusal, about
    /// 2 s, stays visible; plan revision 119, design notes C18). The status is still the system's.
    /// </summary>
    private static Attempt Connect(string address, int port, int? maxRetransmitSeconds)
    {
        if (maxRetransmitSeconds < MinRetransmitSeconds)
        {
            return new Attempt(0, ProbeVerdict.Failed, string.Create(CultureInfo.InvariantCulture, $"a connect bound of {maxRetransmitSeconds} s is below the {MinRetransmitSeconds} s the contract allows"));
        }

        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        if (maxRetransmitSeconds is { } bound)
        {
            socket.SetSocketOption(SocketOptionLevel.Tcp, TcpMaxRetransmit, bound);
        }

        long started = TimeProvider.System.GetTimestamp();
        try
        {
            socket.Connect(new IPEndPoint(IPAddress.Parse(address), port));
            return Attempt.Allowed("connected");
        }
        catch (SocketException error)
        {
            Attempt judged = Judge(error.SocketErrorCode);
            return judged with { Detail = string.Create(CultureInfo.InvariantCulture, $"{judged.Detail} after {TimeProvider.System.GetElapsedTime(started).TotalMilliseconds:F0} ms") };
        }
    }

    private static Attempt Judge(SocketError error) =>
        error == SocketError.ConnectionRefused
            ? new Attempt((long)error, ProbeVerdict.Failed, "refused: nothing listens at the target, so the attempt proved nothing")
            : Attempt.Blocked((long)error, "denied");
}
