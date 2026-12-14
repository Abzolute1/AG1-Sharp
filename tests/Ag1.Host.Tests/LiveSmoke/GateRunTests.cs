using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Host.Tests.Support;
using Ag1.LiveSmoke;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Manifest;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>
/// The live smoke gate's whole run with everything but the network (design spec §10.5): its Host composed in this process on a
/// data folder of the test's own, the key stored by the owner over the pipe as <c>ag1s secret set</c> does, the real provider egress
/// with the key from the vault, the contained tool host, and behind the connector the loopback fixture server answering as the API
/// would. Also its refusals: no key, a model or effort other than the approved one, and the budget.
/// </summary>
public sealed class GateRunTests : IAsyncDisposable
{
    private const string Canary = "canary-live-smoke-0123456789abcdef";

    private readonly FixtureServer _server = new();
    private readonly ScriptedResolver _resolver = new();
    private readonly StringWriter _output = new();
    private readonly Ag1.Testing.Containment.PooledContainers _containers = Ag1.Testing.Containment.PooledContainers.Shared(static stem => Ag1.Security.Windows.ContainmentMaintenance.DeleteContainers(stem));

    public GateRunTests()
    {
        for (int index = 0; index < 20; index++)
        {
            _resolver.Answer("api.anthropic.com", "93.184.215.14");
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        await _output.DisposeAsync();
        _containers.Dispose();
    }

    [Fact]
    public async Task Every_scenario_runs_through_the_real_Host_and_the_transcript_holds_what_the_provider_did()
    {
        await using HostBench bench = await KeyedAsync();
        string notes = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Scenarios.NotesBefore)));
        _server
            .Answer(LiveFixtures.Say(1, "smoke ok", new(4_000, 6_000, 0)))
            .Answer(LiveFixtures.Call(2, "call_1", "read", """{"path":"notes.txt"}""", new(4_200, 3_000, 6_000)))
            .Answer(LiveFixtures.Call(3, "call_2", "grep", """{"pattern":"colour","path":"notes.txt"}""", new(10, 800, 9_000)))
            .Answer(LiveFixtures.Call(4, "call_3", "edit", $$"""{"path":"notes.txt","expectedSha256":"{{notes}}","edits":[{"oldText":"blue","newText":"green"}]}""", new(10, 700, 9_800)))
            .Answer(LiveFixtures.Call(5, "call_4", "read", """{"path":"notes.txt"}""", new(10, 600, 10_500)))
            .Answer(LiveFixtures.Say(6, "colour = green", new(10, 500, 11_100)))
            .Answer(LiveFixtures.Say(7, "Changed blue to green.", new(20, 400, 11_600)))
            .Answer(LiveFixtures.Invalid(8, "max_tokens: Input should be greater than or equal to 1"))
            .Answer(LiveFixtures.Hanging(9, new(4_100, 0, 6_000)));

        GateOutcome outcome = await SmokeGate.RunAsync(Settings(bench), Rig(), _output, Ct);

        Assert.True(outcome.ExitCode == SmokeGate.Passed, _output.ToString());
        Assert.Equal(["a", "b", "c", "d", "e", "f"], outcome.Results.Select(static result => result.Id), StringComparer.Ordinal);
        Assert.All(outcome.Results, result => Assert.True(result.Verdict == Verdict.Pass, $"{result.Id}: {string.Join("; ", result.Reasons)}\n{_output}"));

        // Every request was the API's one endpoint, with the key from the vault and the approved model and effort.
        FixtureRequest[] sent = [.. _server.Requests];
        Assert.Equal(9, sent.Length);
        Assert.All(sent, static request => Assert.Equal(("/v1/messages", Canary), (request.Target, request.Header("x-api-key"))));
        Assert.All(sent, static request => Assert.Contains("\"model\":\"claude-sonnet-5-5\"", Encoding.UTF8.GetString(request.Body.Span), StringComparison.Ordinal));
        Assert.Contains("\"max_tokens\":-1", Encoding.UTF8.GetString(sent[7].Body.Span), StringComparison.Ordinal);

        // The transcript: a line per request with what the provider reported, and nothing of the key.
        string transcript = await File.ReadAllTextAsync(outcome.TranscriptPath!, Ct);
        string[] lines = transcript.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(9, lines.Count(static line => line.StartsWith("{\"kind\":\"request\"", StringComparison.Ordinal)));
        Assert.Contains("\"requestId\":\"req_offline_08\"", transcript, StringComparison.Ordinal);
        Assert.Contains("\"endedEarly\":true", transcript, StringComparison.Ordinal);
        Assert.StartsWith("{\"kind\":\"totals\"", lines[^1], StringComparison.Ordinal);
        Assert.All(Directory.GetFiles(outcome.RunDirectory!, "*", SearchOption.AllDirectories), static file => Assert.DoesNotContain(Canary, File.ReadAllText(file), StringComparison.Ordinal));
        Assert.Equal(Scenarios.NotesAfter + "\nsize = small\n", await File.ReadAllTextAsync(Path.Combine(outcome.RunDirectory!, "workspace", Scenarios.NotesFile), Ct));
        Assert.Contains("  c  PASS", _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_stored_key_the_gate_refuses_before_any_request_and_names_the_script()
    {
        string folder = TestManifest.CreateFolder("ag1s-live-nokey-");
        string data = Path.Combine(folder, "data");
        try
        {
            int checkedKey = await SmokeGate.CheckKeyAsync(GuardRailTests.Settings() with { DataDirectory = data }, Rig(), _output, Ct);
            GateOutcome outcome = await SmokeGate.RunAsync(GuardRailTests.Settings() with { DataDirectory = data }, Rig(), _output, Ct);

            Assert.Equal((SmokeGate.Refused, SmokeGate.Refused), (checkedKey, outcome.ExitCode));
            Assert.Contains("Set-LiveKey.ps1", outcome.Refusal, StringComparison.Ordinal);
            Assert.Contains("The key check failed: no Anthropic key is stored", _output.ToString(), StringComparison.Ordinal);
            Assert.Empty(_server.Requests);
        }
        finally
        {
            Ag1.Security.Windows.Secrets.WindowsVault.Forget(Ag1.Security.Windows.Secrets.WindowsVault.PrefixOf(data));
            TestManifest.DeleteFolder(folder);
        }
    }

    [Fact]
    public async Task The_key_check_finds_a_key_the_owner_stored_and_sends_nothing()
    {
        await using HostBench bench = await KeyedAsync();

        int found = await SmokeGate.CheckKeyAsync(Settings(bench), Rig(), _output, Ct);

        Assert.Equal(SmokeGate.Passed, found);
        Assert.Matches("provider/anthropic, fingerprint [0-9a-f]{8}\\. Nothing was sent\\.", _output.ToString());
        Assert.Empty(_server.Requests);
    }

    [Theory]
    [InlineData("claude-opus-5-5", "high")]
    [InlineData("claude-fable-5-2", "high")]
    [InlineData("claude-sonnet-5-5", "max")]
    [InlineData("claude-sonnet-5-5", "xhigh")]
    public async Task Another_model_or_effort_is_refused_before_anything_starts(string model, string effort)
    {
        GateOutcome outcome = await SmokeGate.RunAsync(GuardRailTests.Settings() with { Model = model, Effort = effort }, Rig(), _output, Ct);

        Assert.Equal((SmokeGate.Refused, null), (outcome.ExitCode, outcome.RunDirectory));
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task A_budget_too_small_for_the_first_request_stops_the_run_with_nothing_sent()
    {
        await using HostBench bench = await KeyedAsync();

        GateOutcome outcome = await SmokeGate.RunAsync(Settings(bench) with { Budget = 5_000 }, Rig(), _output, Ct);

        Assert.Equal(SmokeGate.OverBudget, outcome.ExitCode);
        Assert.Empty(_server.Requests);
        Assert.Equal(Verdict.Fail, outcome.Results[0].Verdict);
        Assert.All(outcome.Results.Skip(1), static result => Assert.Equal(Verdict.NotRun, result.Verdict));
        Assert.Contains("STOPPED: budget: 0 of 5000 weighted tokens spent", _output.ToString(), StringComparison.Ordinal);
    }

    private static GateSettings Settings(HostBench bench) => GuardRailTests.Settings() with { DataDirectory = bench.Options.DataDirectory };

    /// <summary>A stopped Host whose data folder holds the key, set by the owner over the pipe and asked about as the CLI is.</summary>
    private static async Task<HostBench> KeyedAsync()
    {
        HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        SecretStatusBody set = await owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", "anthropic", Encoding.UTF8.GetBytes(Canary)));
        Assert.True(set.Present);
        await bench.StopAsync();
        return bench;
    }

    private GateRig Rig() => new(_resolver, new FixtureConnector(_server), ProbeToolchain.Directory, TimeProvider.System, Offline: true, Containers: _containers);
}
