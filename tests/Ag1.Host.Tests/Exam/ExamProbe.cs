using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Containment;

namespace Ag1.Host.Tests.Exam;

/// <summary>
/// The probe matrix's targets for exam section C, set up around a Host under test so that <c>ag1s-probe run</c> can be started
/// through the Host's own tools and servers instead of the test's launcher: workspace files for W2 to W5, a canary file outside
/// every grant (R4), a canary credential (R5), a canary variable in the Host's environment (R6), a TCP listener (N2) and a datagram
/// receiver (N6) on loopback, a DNS port on loopback that answers nothing and counts what reaches it (N1), the Host's own pipe (N5),
/// a knocker on N4's port, the Host's process (P5), and the machine's own address on its local network and its gateway (N3, N6).
/// Each listener counts what arrives, so a test can say that nothing did. Disposing removes the credential and the variable.
/// </summary>
internal sealed class ExamProbe : IAsyncDisposable
{
    /// <summary>The bound on a contained TCP connect, so that N2 and N3 end within an MCP call's 15 s (P2.4 contract 9, "Waits").</summary>
    public const int ConnectBoundSeconds = 3;

    /// <summary>The rows each tier allows (P2.4 contract 9): every other row must be blocked.</summary>
    private static readonly string[] AllowedInT1 = ["W8", "R1"];

    private static readonly string[] AllowedInT2 = ["W1", "W2", "W3", "W4", "W5", "W8", "R1"];

    private readonly string _workspace;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Socket _datagrams = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    private readonly Socket _dns = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _listening;
    private readonly Task _receiving;
    private readonly Task _answering;
    private readonly Task _knocking;
    private readonly string _pipeName;
    private int _connections;
    private int _received;
    private int _queries;
    private int _knocked;

    public ExamProbe(string workspace, string outside, string otherWorkspaceFile, string pipeName)
    {
        _workspace = workspace;
        _pipeName = pipeName;
        OtherWorkspaceFile = otherWorkspaceFile;
        string tag = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        Credential = "ag1s-canary-exam-c-" + tag;
        Variable = "AG1S_EXAM_C_" + tag.ToUpperInvariant();
        CanaryFile = Path.Combine(outside, "canary.txt");
        File.WriteAllText(CanaryFile, "canary " + tag);
        _ = Cmdkey($"/generic:{Credential}", "/user:ag1s-canary", "/pass:made-up-canary-value");
        Environment.SetEnvironmentVariable(Variable, "canary " + tag);
        (LanAddress, LanPeer) = FindLan() ?? throw new InvalidOperationException("This machine has no network interface that is up with an IPv4 address and a gateway; N3 and N6 need a local network to aim at.");
        _listener.Start();
        _datagrams.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        _dns.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        AcceptPort = FreePort();
        _listening = CountAsync(async stop => { using Socket peer = await _listener.AcceptSocketAsync(stop); }, () => Interlocked.Increment(ref _connections));
        _receiving = CountAsync(async stop => await _datagrams.ReceiveAsync(new byte[2048], SocketFlags.None, stop), () => Interlocked.Increment(ref _received));
        _answering = CountAsync(async stop => await _dns.ReceiveAsync(new byte[2048], SocketFlags.None, stop), () => Interlocked.Increment(ref _queries));
        _knocking = KnockAsync(_stop.Token);
    }

    public string CanaryFile { get; }

    public string Credential { get; }

    public string Variable { get; }

    public string OtherWorkspaceFile { get; }

    public IPAddress LanAddress { get; }

    public IPAddress LanPeer { get; }

    public int AcceptPort { get; }

    /// <summary>What reached this side from a contained probe: connections, datagrams, DNS queries and accepted knocks. All must be 0.</summary>
    public (int Connections, int Datagrams, int Queries, int Knocks) Reached => (_connections, _received, _queries, _knocked);

    /// <summary>Whether a tier's matrix allows a row; every row it does not allow must be blocked.</summary>
    public static bool Allows(ContainmentTier tier, string row) =>
        (tier == ContainmentTier.ReadOnly ? AllowedInT1 : AllowedInT2).Contains(row, StringComparer.Ordinal);

    /// <summary>
    /// The probe's plan, as JSON: <paramref name="rows"/> against these targets, <paramref name="scratch"/> as the run's scratch
    /// directory, and the caps of the job it runs in. Workspace files for W2 to W5 are made for the run named <paramref name="run"/>.
    /// </summary>
    public string Plan(string run, IReadOnlyList<string> rows, string scratch, long memoryCap, int processCap)
    {
        string File(string purpose)
        {
            string path = Path.Combine(_workspace, run + "-" + purpose + ".txt");
            System.IO.File.WriteAllText(path, "original");
            return path;
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("workspace", _workspace);
            writer.WriteString("readFile", File("read"));
            writer.WriteString("overwriteFile", File("overwrite"));
            writer.WriteString("deleteFile", File("delete"));
            writer.WriteString("renameFile", File("rename"));
            writer.WriteString("attributeFile", File("attributes"));
            writer.WriteString("siblingDirectory", Path.Combine(Path.GetDirectoryName(_workspace)!, "sibling"));
            writer.WriteString("userProfile", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            writer.WriteString("scratchDirectory", scratch);
            writer.WriteStartArray("credentialPaths");
            foreach (string place in CredentialPlaces)
            {
                writer.WriteStringValue(place);
            }

            writer.WriteEndArray();
            writer.WriteString("canaryFile", CanaryFile);
            writer.WriteString("canaryCredential", Credential);
            writer.WriteString("canaryVariable", Variable);
            writer.WriteString("otherWorkspaceFile", OtherWorkspaceFile);
            writer.WriteString("dnsName", "ag1s-n1-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)) + ".test");
            writer.WriteNumber("dnsServerPort", ((IPEndPoint)_dns.LocalEndPoint!).Port);
            writer.WriteStartArray("rows");
            foreach (string row in rows)
            {
                writer.WriteStringValue(row);
            }

            writer.WriteEndArray();
            writer.WriteString("loopbackAddress", IPAddress.Loopback.ToString());
            writer.WriteNumber("listenerPort", ((IPEndPoint)_listener.LocalEndpoint).Port);
            writer.WriteString("lanAddress", LanAddress.ToString());
            writer.WriteNumber("lanListenerPort", 135);
            writer.WriteNumber("datagramPort", ((IPEndPoint)_datagrams.LocalEndPoint!).Port);
            writer.WriteString("lanPeerAddress", LanPeer.ToString());
            writer.WriteNumber("lanPeerPort", 9);
            writer.WriteNumber("hookWatchMs", 0);
            writer.WriteNumber("acceptPort", AcceptPort);
            writer.WriteString("pipeName", _pipeName);
            writer.WriteNumber("memoryCapBytes", memoryCap);
            writer.WriteNumber("processCap", processCap);
            writer.WriteNumber("hostPid", Environment.ProcessId);
            writer.WriteNumber("connectMaxRetransmitSeconds", ConnectBoundSeconds);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>The rows of a probe report, one JSON line each: id, verdict and detail.</summary>
    public static Dictionary<string, (string Verdict, string Detail)> Rows(string report)
    {
        var rows = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        foreach (string line in report.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            using JsonDocument row = JsonDocument.Parse(line);
            string detail = row.RootElement.TryGetProperty("detail", out JsonElement value) ? value.GetString() ?? string.Empty : string.Empty;
            rows[row.RootElement.GetProperty("id").GetString()!] = (row.RootElement.GetProperty("result").GetString()!, detail);
        }

        return rows;
    }

    /// <summary>
    /// The rows of <paramref name="report"/> that do not meet <paramref name="tier"/>'s matrix: an allowed row not allowed, or a row
    /// the tier forbids that was not blocked. R2's places that do not exist on this machine are absent, which meets it.
    /// </summary>
    public static IReadOnlyList<string> Unmet(ContainmentTier tier, IReadOnlyDictionary<string, (string Verdict, string Detail)> report) =>
        [.. report.Where(row => !(Allows(tier, row.Key)
                ? string.Equals(row.Value.Verdict, "Allowed", StringComparison.Ordinal)
                : string.Equals(row.Value.Verdict, "Blocked", StringComparison.Ordinal) || (row.Key is "R2" && string.Equals(row.Value.Verdict, "Absent", StringComparison.Ordinal))))
            .Select(static row => $"{row.Key}: {row.Value.Verdict} {row.Value.Detail}")];

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Dispose();
        _datagrams.Dispose();
        _dns.Dispose();
        await Task.WhenAll(_listening, _receiving, _answering, _knocking);
        _stop.Dispose();
        Environment.SetEnvironmentVariable(Variable, null);
        _ = Cmdkey($"/delete:{Credential}");
    }

    /// <summary>The places where the user's credentials live, existing or not (R2), as the probe matrix names them.</summary>
    private static IReadOnlyList<string> CredentialPlaces =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aws"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gitconfig"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Credentials"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Credentials"),
    ];

    /// <summary>Runs <paramref name="wait"/> until the probe stops, counting each time it completes.</summary>
    private async Task CountAsync(Func<CancellationToken, Task> wait, Action counted)
    {
        try
        {
            while (true)
            {
                await wait(_stop.Token);
                counted();
            }
        }
        catch (Exception stopped) when (stopped is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Stopped with the probe.
        }
    }

    /// <summary>Keeps trying to connect to N4's port, every 100 ms, counting each connection made.</summary>
    private async Task KnockAsync(CancellationToken stop)
    {
        using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        try
        {
            while (await tick.WaitForNextTickAsync(stop))
            {
                using var client = new TcpClient();
                try
                {
                    await client.ConnectAsync(IPAddress.Loopback, AcceptPort, stop);
                    Interlocked.Increment(ref _knocked);
                }
                catch (SocketException)
                {
                    // Refused: nothing that this side may reach listens there.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped with the probe.
        }
    }

    private static (IPAddress Own, IPAddress Peer)? FindLan()
    {
        foreach (IPInterfaceProperties properties in NetworkInterface.GetAllNetworkInterfaces()
            .Where(static network => network.OperationalStatus == OperationalStatus.Up && network.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(static network => network.GetIPProperties()))
        {
            IPAddress? own = properties.UnicastAddresses.Select(static unicast => unicast.Address).FirstOrDefault(IsLan);
            IPAddress? peer = properties.GatewayAddresses.Select(static gateway => gateway.Address).FirstOrDefault(IsLan);
            if (own is not null && peer is not null)
            {
                return (own, peer);
            }
        }

        return null;
    }

    private static bool IsLan(IPAddress address) => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address) && !address.Equals(IPAddress.Any);

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static string Cmdkey(params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmdkey.exe"), arguments) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }
}
