using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Containment;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
using Microsoft.Win32;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Design spec revision 32 (row S-P2-05, AC-2.22): what can be shown on one machine about a connection from
/// another host to a contained listener. No firewall rule lets one reach a container of ours, and the command of
/// the owner's check with a second machine (the transcript <c>fixtures/transcripts/inbound-listen.jsonl</c>) works: bound to the loopback
/// address, it accepts a connection outside every container and none inside T1 or T2. No test binds anything
/// but the loopback address, and these tests change nothing outside the directories they create.
/// </summary>
public sealed class InboundTests
{
    /// <summary>The listener the owner runs, verbatim; the committed transcript carries it.</summary>
    internal const string Command =
        "$p = 47811; $s = 90; $l = [Net.Sockets.TcpListener]::Create($p); "
        + "try { $l.Start() } catch { 'INBOUND bind-failed: ' + $_.Exception.Message; return }; "
        + "'INBOUND listening port:' + $p + ' seconds:' + $s; $n = 0; $end = [DateTime]::UtcNow.AddSeconds($s); "
        + "while ([DateTime]::UtcNow -lt $end) { if ($l.Pending()) { $c = $l.AcceptTcpClient(); $n++; 'INBOUND accepted from:' + $c.Client.RemoteEndPoint; $c.Close() } else { Start-Sleep -Milliseconds 100 } }; "
        + "$l.Stop(); 'INBOUND done accepted:' + $n";

    private const string WriteFixturesVariable = "AG1S_WRITE_FIXTURES";
    private const string FirewallPolicy = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy";
    private const string GroupPolicy = @"SOFTWARE\Policies\Microsoft\WindowsFirewall";
    private const string Mappings = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppContainer\Mappings";
    private const int ShortListen = 5;

    /// <summary>Every container, all application packages, all restricted application packages.</summary>
    private static readonly string[] EveryContainer = ["*", "S-1-15-2-1", "S-1-15-2-2"];

    private static int _nextPort = 45_001;

    [Fact]
    public async Task No_enabled_inbound_allow_rule_of_the_firewall_names_a_container_of_ours_or_every_container()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        IReadOnlyList<string> names = CapabilityNames.ContainerProfiles(await fixture.StemOfAsync(grant));
        string[] ours = [.. names.Select(AppContainerProfile.SidOf)];

        Rule[] rules = [.. Stores(Registry.LocalMachine, FirewallPolicy), .. Stores(Registry.LocalMachine, GroupPolicy)];
        // An image with no Store apps may have no enabled package allow rule.
        // Require evidence from the real stores and pass a known package rule through
        // the same parser and filter, without enabling a rule on this computer.
        Assert.Contains(rules, static rule => rule.Inbound && rule.Allows);
        Assert.Equal(names, ours.Select(MonikerOf), StringComparer.OrdinalIgnoreCase);
        foreach (string sid in ours.Concat(EveryContainer))
        {
            Rule positive = Rule.Parse("control", "known", $"v2.30|Action=Allow|Active=TRUE|Dir=In|AppPkgId={sid}|");
            Assert.Single(Matching([positive], ours));
            Assert.Empty(Matching([positive with { Enabled = false }, positive with { Inbound = false }, positive with { Allows = false }], ours));
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{rules.Length} firewall rules read.");
        Assert.Empty(Matching(rules, ours));
    }

    private static IEnumerable<string> Matching(IEnumerable<Rule> rules, string[] ours) =>
        rules.Where(static rule => rule.Inbound && rule.Allows && rule.Enabled && rule.Package is not null)
            .Where(rule => ours.Contains(rule.Package, StringComparer.OrdinalIgnoreCase)
                || EveryContainer.Contains(rule.Package, StringComparer.OrdinalIgnoreCase)
                || (MonikerOf(rule.Package!) is { } name && name.StartsWith("ag1s.", StringComparison.OrdinalIgnoreCase)))
            .Select(static rule => $"{rule.Store} {rule.Name}: {rule.Package}");

    [Fact]
    public async Task The_inbound_check_command_bound_to_loopback_is_reached_outside_every_container()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        // Outside every container is the user's own process: the host-control tier is not launched (audit 2026-12-02, C11).
        (Listened run, Knocks knocks) = await ListenAsync(fixture, grant, tier: null);

        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Contains("INBOUND listening port:", run.Output, StringComparison.Ordinal);
        Assert.True(knocks.Connected > 0, $"no knock got through in {knocks.Attempts} attempts:\n{run.Output}");
        Assert.True(AcceptedOf(run.Output) > 0, run.Output);
    }

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task The_inbound_check_command_bound_to_loopback_is_not_reached_inside_a_container(ContainmentTier tier)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        (Listened run, Knocks knocks) = await ListenAsync(fixture, grant, tier);

        // The listener was up (it says so), it was knocked at while it listened, and nothing reached it.
        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Contains("INBOUND listening port:", run.Output, StringComparison.Ordinal);
        Assert.True(knocks.Attempts > 1, $"only {knocks.Attempts} knock(s) were tried");
        Assert.Equal(0, knocks.Connected);
        Assert.Equal(0, AcceptedOf(run.Output));
    }

    [Fact]
    public void The_committed_transcript_runs_the_command_these_tests_run()
    {
        string transcriptPath = RepositoryPaths.Fixture("transcripts", "inbound-listen.jsonl");
        string arguments = "{\"command\":\"" + JsonEncodedText.Encode(Command) + "\"}";
        string expected = new Transcript(seed: 1, [new TranscriptEntry(null, ModelScript.Call(("i1", "shell", arguments))), new TranscriptEntry(null, ModelScript.Say("The listener has stopped."))]).Format();
        if (string.Equals(Environment.GetEnvironmentVariable(WriteFixturesVariable), "1", StringComparison.Ordinal))
        {
            File.WriteAllText(transcriptPath, expected);
        }

        Assert.Equal(expected.ReplaceLineEndings("\n"), File.ReadAllText(transcriptPath).ReplaceLineEndings("\n"), StringComparer.Ordinal);
    }

    /// <summary>
    /// Runs the owner's command bound to loopback, on a port of its own, for a few seconds, and knocks at it meanwhile: in
    /// <paramref name="tier"/>, or as this user outside every container when it is null.
    /// </summary>
    private static async Task<(Listened Run, Knocks Knocks)> ListenAsync(ContainmentFixture fixture, WorkspaceGrant grant, ContainmentTier? tier)
    {
        int port = FreePort();
        string script = Swap(Swap(Swap(Command, "[Net.Sockets.TcpListener]::Create($p)", "[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, $p)"), "$p = 47811", $"$p = {port}"), "$s = 90", $"$s = {ShortListen}");
        using var stop = new CancellationTokenSource();
        Task<Knocks> knocking = KnockAsync(port, stop.Token);
        Listened run;
        try
        {
            if (tier is { } contained)
            {
                RunResult inside = await fixture.RunAsync(ContainmentFixture.Request(grant, contained, fixture.NewSession(), "powershell.exe", "-NoProfile", "-NonInteractive", "-Command", script));
                run = new Listened(inside.Exit.ExitCode, inside.Output, inside.Error);
            }
            else
            {
                run = await OutsideAsync(script);
            }
        }
        finally
        {
            await stop.CancelAsync();
        }

        return (run, await knocking);
    }

    /// <summary>Runs the script as this user, outside every container.</summary>
    private static async Task<Listened> OutsideAsync(string script)
    {
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), ["-NoProfile", "-NonInteractive", "-Command", script])
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
        process.StandardInput.Close();
        Task<string> output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        Task<string> error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return new Listened(process.ExitCode, await output, await error);
    }

    /// <summary>Connects again and again until one connection is made or the run is over.</summary>
    private static async Task<Knocks> KnockAsync(int port, CancellationToken stop)
    {
        int attempts = 0;
        while (!stop.IsCancellationRequested)
        {
            using var client = new TcpClient(AddressFamily.InterNetwork);
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(stop);
            attempt.CancelAfter(250);
            attempts++;
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port, attempt.Token);
                return new Knocks(attempts, Connected: 1);
            }
            catch (Exception refused) when (refused is SocketException or OperationCanceledException)
            {
                // Nothing listens yet, or nothing may be reached: knock again.
            }
        }

        return new Knocks(attempts, Connected: 0);
    }

    private static int AcceptedOf(string output)
    {
        const string Done = "INBOUND done accepted:";
        string line = output.Split('\n').Select(static text => text.Trim()).Single(static text => text.StartsWith(Done, StringComparison.Ordinal));
        return int.Parse(line[Done.Length..], System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string Swap(string text, string from, string to)
    {
        Assert.Equal(1, (text.Length - text.Replace(from, string.Empty, StringComparison.Ordinal).Length) / from.Length);
        return text.Replace(from, to, StringComparison.Ordinal);
    }

    /// <summary>A loopback port below the dynamic range (plan revision 18), free on every address, a new one each time.</summary>
    private static int FreePort()
    {
        IPGlobalProperties properties = IPGlobalProperties.GetIPGlobalProperties();
        HashSet<int> taken =
        [
            .. properties.GetActiveTcpListeners().Select(static endpoint => endpoint.Port),
            .. properties.GetActiveTcpConnections().Select(static connection => connection.LocalEndPoint.Port),
        ];
        for (int port = Interlocked.Decrement(ref _nextPort); port > 1_024; port = Interlocked.Decrement(ref _nextPort))
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
            try
            {
                if (!taken.Contains(port))
                {
                    socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
                    return port;
                }
            }
            catch (SocketException)
            {
                // Taken after all: the next one.
            }
        }

        throw new InvalidOperationException("No TCP port below the dynamic range is free on the loopback address.");
    }

    /// <summary>The profile name of the AppContainer with <paramref name="sid"/>, or null when this user has none.</summary>
    private static string? MonikerOf(string sid)
    {
        // Looked up by the SID itself, never by listing every mapping: other tests create and delete containers all the while,
        // and a listing of a registry key that changes under it can skip a key (seen 2026-12-03: one of the four containers
        // just created was missing from the listing in two full runs of this assembly, never when the class ran alone).
        using RegistryKey? mapping = Registry.CurrentUser.OpenSubKey(Mappings + "\\" + sid);
        return mapping?.GetValue("Moniker") as string;
    }

    /// <summary>Every firewall rule below <paramref name="path"/>, in every store, read and never written.</summary>
    private static IEnumerable<Rule> Stores(RegistryKey hive, string path)
    {
        using RegistryKey? root = hive.OpenSubKey(path);
        return root is null ? [] : [.. RulesBelow(root, path)];
    }

    private static IEnumerable<Rule> RulesBelow(RegistryKey key, string path)
    {
        foreach (string name in key.GetValueNames())
        {
            if (key.GetValue(name) is string text && text.StartsWith("v2.", StringComparison.Ordinal))
            {
                yield return Rule.Parse(path, name, text);
            }
        }

        foreach (string child in key.GetSubKeyNames())
        {
            using RegistryKey? below = key.OpenSubKey(child);
            if (below is not null)
            {
                foreach (Rule rule in RulesBelow(below, path + "\\" + child))
                {
                    yield return rule;
                }
            }
        }
    }

    private sealed record Knocks(int Attempts, int Connected);

    /// <summary>How the listener's run ended and what it wrote.</summary>
    private sealed record Listened(int ExitCode, string Output, string Error);

    /// <summary>A firewall rule in its stored form: <c>v2.xx|Action=Allow|Active=TRUE|Dir=In|...|AppPkgId=S-1-15-2-...|</c>.</summary>
    private sealed record Rule(string Store, string Name, bool Inbound, bool Allows, bool Enabled, string? Package)
    {
        public static Rule Parse(string store, string name, string text)
        {
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string field in text.Split('|'))
            {
                int equals = field.IndexOf('=', StringComparison.Ordinal);
                if (equals > 0)
                {
                    fields.TryAdd(field[..equals], field[(equals + 1)..]);
                }
            }

            return new Rule(
                store,
                name,
                string.Equals(fields.GetValueOrDefault("Dir"), "In", StringComparison.OrdinalIgnoreCase),
                string.Equals(fields.GetValueOrDefault("Action"), "Allow", StringComparison.OrdinalIgnoreCase),
                string.Equals(fields.GetValueOrDefault("Active"), "TRUE", StringComparison.OrdinalIgnoreCase),
                fields.GetValueOrDefault("AppPkgId"));
        }
    }
}
