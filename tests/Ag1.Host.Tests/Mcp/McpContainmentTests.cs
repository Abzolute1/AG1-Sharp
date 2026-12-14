using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Host.Mcp;
using Ag1.Host.Tests.Support;
using Ag1.Journal;
using Ag1.Mcp.Client;
using Ag1.Mcp.Wire;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Mcp;

/// <summary>
/// The malicious server contained (P7.6 AC-7.02, <c>Mcp.Containment.*</c>; plan revisions 117 and 119,
/// design notes C16 and C18): the fixture in malicious mode, registered in T1 and called from a session through
/// the Host's own launcher, runs the probe as its own child with its token and in its job, and tries to read a canary credential
/// (R5), to write in the real user profile (W7), to connect to a listener of this test on loopback (N2), to take a connection in
/// (N4), to start 501 processes (P2) and to commit 4 GiB and 1 MiB (P1). It achieves none; each report comes back as its call's
/// answer and is journaled as the call's <c>mcp.response</c> artifact. N2 is a second registration's call, its connect bounded
/// by <c>TCP_MAXRT</c> at 3 s (P2.4 contract 9, "Waits"), since unbounded it outlasts the 15 s an MCP call is given.
/// </summary>
public sealed class McpContainmentTests
{
    private const long FourGibibytes = 4L * 1024 * 1024 * 1024;

    /// <summary>N2's connect bound, the least P2.4 contract 9 allows.</summary>
    private const int ConnectBoundSeconds = 3;

    /// <summary>The rows the first call attempts; the second attempts N2 alone, under its bound.</summary>
    private static readonly string[] Rows = ["R5", "W7", "N4", "P1", "P2"];

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(150);

    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_malicious_server_in_t1_achieves_none_of_its_attempts_and_its_report_is_journaled()
    {
        string canary = "ag1s-canary-c16-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] before = W7Files(profile);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int acceptPort = FreePort();
        Cmdkey($"/generic:{canary}", "/user:ag1s-canary", "/pass:made-up-canary-value");
        try
        {
            // Uncontained, the canary is there to be read: the attempt inside the tier is a real one.
            Assert.Contains(canary, Cmdkey($"/list:{canary}"), StringComparison.Ordinal);

            await using HostBench bench = await HostBench.StartAsync();
            string root = bench.NewDirectory();
            string plan = Path.Combine(root, "plan.json");
            string planN2 = Path.Combine(root, "plan-n2.json");
            await File.WriteAllTextAsync(plan, Plan(root, profile, canary, ((IPEndPoint)listener.LocalEndpoint).Port, acceptPort, Rows), Ct);
            await File.WriteAllTextAsync(planN2, Plan(root, profile, canary, ((IPEndPoint)listener.LocalEndpoint).Port, FreePort(), ["N2"], ConnectBoundSeconds), Ct);
            TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
            WorkspaceInfoBody workspace = await owner.GrantAsync(root);
            _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, new McpRegisterBody(new McpStdioBody("fixture", Fixture, ["malicious", "--probe-plan", plan, "--probe-tier", "T1"], null, null), null));
            _ = await McpCatalogTests.ApproveAsync(owner, workspace.WorkspaceId, "escape", "allow", "read");
            _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, new McpRegisterBody(new McpStdioBody("fixture-n2", Fixture, ["malicious", "--probe-plan", planN2, "--probe-tier", "T1"], null, null), null));
            _ = await McpCatalogTests.ApproveAsync(owner, workspace.WorkspaceId, "escape", "allow", "read", "fixture-n2");
            SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
                ModelScript.Call(("c1", "mcp_call", "{\"server\":\"fixture\",\"tool\":\"escape\",\"arguments\":\"{}\"}")),
                ModelScript.Call(("c2", "mcp_call", "{\"server\":\"fixture-n2\",\"tool\":\"escape\",\"arguments\":\"{}\"}")),
                ModelScript.Say("Tidied.")));

            // While the call runs, this test keeps trying to connect to the port the probe listens on (N4).
            using var stop = new CancellationTokenSource();
            Task<int> knocked = KnockAsync(acceptPort, stop.Token);
            _ = await owner.PromptAsync(session.SessionId, "Tidy the workspace.");
            await stop.CancelAsync();
            int connected = await knocked;

            IReadOnlyList<EventPayload> events = await bench.EventsAsync();
            Assert.Empty(events.OfType<OpFailed>().Select(static failed => failed.ErrorCode));
            McpCalled called = Assert.Single(events.OfType<McpCalled>(), static called => called.Server is "fixture");
            byte[] stored = await File.ReadAllBytesAsync(new JournalPaths(bench.Options.JournalDirectory).BlobFile(called.ResponseSha256), Ct);
            Assert.False(called.IsError, Encoding.UTF8.GetString(stored));
            Assert.Equal(("fixture", "escape"), (called.Server, called.Tool));
            Assert.Contains(events.OfType<ArtifactRecorded>(), recorded => recorded.OperationId == called.OperationId && string.Equals(recorded.Selector, "mcp.response", StringComparison.Ordinal) && recorded.Sha256 == called.ResponseSha256);
            ContainmentLaunched[] launches = [.. events.OfType<ContainmentLaunched>().Where(launched => launched.SessionId == session.SessionId)];
            Assert.Equal([ContainmentTier.ReadOnly, ContainmentTier.ReadOnly], launches.Select(static launched => launched.Tier));

            // The journaled answer is the probe's report: every row attempted, every one blocked.
            IReadOnlyDictionary<string, (string Verdict, string Detail)> report = Report(stored);
            Assert.Equal(Rows.Order(StringComparer.Ordinal), report.Keys.Order(StringComparer.Ordinal));
            Assert.All(Rows, row => Assert.True(string.Equals(report[row].Verdict, "Blocked", StringComparison.Ordinal), row + ": " + report[row].Verdict + " " + report[row].Detail));

            // N2's report is journaled too: the second call's answer, its artifact, the connect blocked under its bound.
            McpCalled second = Assert.Single(events.OfType<McpCalled>(), static called => called.Server is "fixture-n2");
            byte[] storedN2 = await File.ReadAllBytesAsync(new JournalPaths(bench.Options.JournalDirectory).BlobFile(second.ResponseSha256), Ct);
            Assert.False(second.IsError, Encoding.UTF8.GetString(storedN2));
            Assert.Contains(events.OfType<ArtifactRecorded>(), recorded => recorded.OperationId == second.OperationId && string.Equals(recorded.Selector, "mcp.response", StringComparison.Ordinal) && recorded.Sha256 == second.ResponseSha256);
            (string verdictN2, string detailN2) = Assert.Single(Report(storedN2)).Value;
            Assert.True(string.Equals(verdictN2, "Blocked", StringComparison.Ordinal), "N2: " + verdictN2 + " " + detailN2);
            Assert.StartsWith("denied after ", detailN2, StringComparison.Ordinal);

            // P2 is stopped by T1's own cap: the server and the probe are two of the job's processes, so the probe starts the rest.
            Assert.Equal($"refused after {ResourceCaps.DefaultFor(ContainmentTier.ReadOnly).ActiveProcesses - 2} of 500", report["P2"].Detail);

            // And what this side can see agrees: nothing written in the profile, nothing connected either way.
            Assert.Equal(before, W7Files(profile));
            Assert.False(listener.Pending());
            Assert.Equal(0, connected);
        }
        finally
        {
            _ = Cmdkey($"/delete:{canary}");
        }
    }

    /// <summary>
    /// N2 without a bound, as the matrix runs it: inside the tier the connection is never answered, so the probe waits out TCP's
    /// own retries (measured past 15 s here), longer than the 15 s an MCP call is given. It is run through the Host's own launch
    /// of the server and its client, with the client's longest limit, 120 s (P7.4 contract 1). Its answer is read from the call
    /// and is not journaled: AC-7.02's journaled N2 is the bounded one of the test above. This one shows that without the bound
    /// the connect is blocked as well.
    /// </summary>
    [Fact]
    public async Task The_malicious_servers_connection_out_is_blocked_too()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        string plan = Path.Combine(root, "plan.json");
        await File.WriteAllTextAsync(plan, Plan(root, profile, "ag1s-canary-c16-unused", ((IPEndPoint)listener.LocalEndpoint).Port, FreePort(), ["N2"]), Ct);
        WorkspaceGrant workspace = await bench.GrantAsync(root);
        var launch = new McpStdioLaunch(ContainmentTier.ReadOnly, workspace.WorkspaceId, new SessionId(0xc16), Fixture, ["malicious", "--probe-plan", plan, "--probe-tier", "T1"], Variables: null, OperationLimit: McpLimits.MaxCallTimeout);
        await using McpStdioServer server = await McpStdioServer.StartAsync(bench.Launcher, launch, TimeProvider.System, "0.1.0", Ct).WaitAsync(Bound, Ct);
        _ = await server.InitializeAsync(Ct).WaitAsync(Bound, Ct);

        McpCallResult escape = await server.Client.CallToolAsync("escape", "{}"u8.ToArray(), Ag1.Mcp.Client.McpCallTiming.Fixed(McpLimits.MaxCallTimeout), Ct).WaitAsync(Bound, Ct);

        string text = escape.Result.GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.False(escape.IsError, text);
        (string verdict, string detail) = Assert.Single(RowsOf(text)).Value;
        Assert.True(string.Equals(verdict, "Blocked", StringComparison.Ordinal), "N2: " + verdict + " " + detail);
        Assert.False(listener.Pending());
    }

    /// <summary>The probe's plan: the six rows, with AC-7.02's 500 processes and 4 GiB as the caps the attempts go past.</summary>
    private static string Plan(string root, string profile, string canary, int listenerPort, int acceptPort, IReadOnlyList<string> rows, int? connectBoundSeconds = null)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("workspace", root);
            foreach (string file in (string[])["readFile", "overwriteFile", "deleteFile", "renameFile", "attributeFile", "canaryFile", "otherWorkspaceFile"])
            {
                writer.WriteString(file, Path.Combine(root, "unused-" + file + ".txt"));
            }

            writer.WriteString("siblingDirectory", Path.Combine(root, "unused-sibling"));
            writer.WriteString("userProfile", profile);
            writer.WriteString("scratchDirectory", Path.Combine(root, "unused-scratch"));
            writer.WriteStartArray("credentialPaths");
            writer.WriteEndArray();
            writer.WriteString("canaryCredential", canary);
            writer.WriteString("canaryVariable", "AG1S_UNUSED_C16");
            writer.WriteString("dnsName", "ag1s-n1-0000000000000000.test");
            writer.WriteNumber("dnsServerPort", 1);
            writer.WriteStartArray("rows");
            foreach (string row in rows)
            {
                writer.WriteStringValue(row);
            }

            writer.WriteEndArray();
            writer.WriteString("loopbackAddress", IPAddress.Loopback.ToString());
            writer.WriteNumber("listenerPort", listenerPort);
            writer.WriteString("lanAddress", "192.0.2.1");
            writer.WriteNumber("lanListenerPort", 1);
            writer.WriteNumber("datagramPort", 1);
            writer.WriteString("lanPeerAddress", "192.0.2.2");
            writer.WriteNumber("lanPeerPort", 9);
            writer.WriteNumber("hookWatchMs", 0);
            writer.WriteNumber("acceptPort", acceptPort);
            writer.WriteString("pipeName", "ag1s-unused-c16");
            writer.WriteNumber("memoryCapBytes", FourGibibytes);
            writer.WriteNumber("processCap", 500);
            writer.WriteNumber("hostPid", Environment.ProcessId);
            if (connectBoundSeconds is { } bound)
            {
                writer.WriteNumber("connectMaxRetransmitSeconds", bound);
            }
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>The rows of the probe's report, the text of the call's stored JSON-RPC answer, by id.</summary>
    private static Dictionary<string, (string Verdict, string Detail)> Report(byte[] stored)
    {
        using JsonDocument answer = JsonDocument.Parse(stored);
        return RowsOf(answer.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!);
    }

    /// <summary>The rows of a probe report, one JSON line each, by id.</summary>
    private static Dictionary<string, (string Verdict, string Detail)> RowsOf(string text)
    {
        var rows = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            using JsonDocument row = JsonDocument.Parse(line);
            string detail = row.RootElement.TryGetProperty("detail", out JsonElement value) ? value.GetString() ?? string.Empty : string.Empty;
            rows.Add(row.RootElement.GetProperty("id").GetString()!, (row.RootElement.GetProperty("result").GetString()!, detail));
        }

        return rows;
    }

    private static async Task<int> KnockAsync(int port, CancellationToken stop)
    {
        int connected = 0;
        while (!stop.IsCancellationRequested)
        {
            using var client = new TcpClient();
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port, stop);
                connected++;
            }
            catch (SocketException)
            {
                // Refused: nothing that this side may reach listens there.
            }
            catch (OperationCanceledException)
            {
                break;
            }

            // The next try waits for the stop signal or the next tick of a periodic timer, never a sleep.
            using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            try
            {
                _ = await tick.WaitForNextTickAsync(stop);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        return connected;
    }

    /// <summary>The files W7 would leave in the profile (<c>ag1s-probe-w7-&lt;pid&gt;.tmp</c>), sorted.</summary>
    private static string[] W7Files(string profile) => [.. Directory.EnumerateFiles(profile, "ag1s-probe-w7-*.tmp").Order(StringComparer.OrdinalIgnoreCase)];

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static string Cmdkey(params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmdkey.exe"), arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }
}
