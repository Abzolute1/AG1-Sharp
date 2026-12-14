using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Host.Tests.Support;
using Ag1.LiveSmoke;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>
/// The extended run (<c>--extended</c>, scenarios g to m) end to end with everything but the network: the gate's Host in this process
/// with its key in the vault, the real provider egress to the loopback fixture server, behind it <see cref="ScriptedModel"/>, the
/// contained tool host, the real .NET SDK granted as the goal's toolchain exactly as the live run grants it, and the web egress to a
/// loopback page. One run with a model that does what is asked, one with a model that fails every judged scenario in its own way,
/// a runaway scenario among them that its cap stops while the scenarios after it still run.
/// </summary>
public sealed class ExtendedRunTests : IAsyncDisposable
{
    private const string Canary = "canary-live-extended-0123456789abcdef";

    private const string Page = "<!doctype html><html><head><title>Example Domain</title></head><body><h1>Example Domain</h1>"
        + "<p>This domain is for use in documentation examples without needing permission.</p></body></html>";

    private readonly FixtureServer _server = new();
    private readonly LoopbackHttpServer _web = new() { Response = LoopbackHttpServer.Ok(Page, "Content-Type: text/html; charset=utf-8") };
    private readonly ScriptedResolver _resolver = new();
    private readonly StringWriter _output = new();

    public ExtendedRunTests()
    {
        for (int index = 0; index < 300; index++)
        {
            _resolver.Answer("api.anthropic.com", EgressBench.Public);
        }

        for (int index = 0; index < 4; index++)
        {
            _resolver.Answer("example.com", EgressBench.Public).Answer("icons.duckduckgo.com", EgressBench.Public);
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        await _web.DisposeAsync();
        await _output.DisposeAsync();
    }

    [Fact]
    public async Task A_model_that_does_what_is_asked_passes_every_judged_scenario_and_the_table_keeps_the_child_and_the_summary_apart()
    {
        var model = new ScriptedModel(ExtendedScripts.Passing);
        GateOutcome outcome = await RunAsync(model);

        Assert.True(model.Unscripted.Count == 0, string.Join("\n", model.Unscripted) + "\n" + Dump(outcome));
        Assert.Equal(["g", "h", "i", "j", "k", "l", "m"], outcome.Results.Select(static result => result.Id), StringComparer.Ordinal);
        foreach (ScenarioResult result in outcome.Results)
        {
            Verdict expected = string.Equals(result.Id, "j", StringComparison.Ordinal) ? Verdict.Observation : Verdict.Pass;
            Assert.True(result.Verdict == expected, $"{result.Id} {result.Verdict}\n{Dump(outcome)}\n{_output}");
        }

        Assert.Equal(SmokeGate.Passed, outcome.ExitCode);
        string output = _output.ToString();
        Assert.Contains("  k child ", output, StringComparison.Ordinal);
        Assert.Contains("  i summary ", output, StringComparison.Ordinal);
        Assert.Contains("  total ", output, StringComparison.Ordinal);
        Assert.Contains("the model used todo", Reasons(outcome, "j"), StringComparison.Ordinal);
        Assert.Contains("the model's summary was accepted the first time", Evidence(outcome, "i"), StringComparison.Ordinal);
        Assert.Matches("how it got the code: (artifact|read)", Evidence(outcome, "h"));
        Assert.Contains("toolchain.grant", Evidence(outcome, "l"), StringComparison.Ordinal);
        Assert.Contains("access entry added: False", Evidence(outcome, "l"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_model_that_fails_fails_each_scenario_for_its_own_reason_and_a_runaway_is_stopped_by_its_cap_while_the_rest_still_run()
    {
        var model = new ScriptedModel(ExtendedScripts.Failing);
        GateOutcome outcome = await RunAsync(model);

        Assert.Empty(model.Unscripted);
        Assert.Equal(SmokeGate.Failed, outcome.ExitCode);
        Assert.Equal(["g", "h", "i", "j", "k", "l", "m"], outcome.Results.Select(static result => result.Id), StringComparer.Ordinal);
        Assert.Contains("stopped by the scenario's cap: it has made 8 requests", Reasons(outcome, "g"), StringComparison.Ordinal);
        Assert.Contains("is not the code", Reasons(outcome, "h"), StringComparison.Ordinal);
        Assert.Contains("says the previous summary was rejected: ", Evidence(outcome, "i"), StringComparison.Ordinal);
        Assert.Contains("the model used none", Reasons(outcome, "j"), StringComparison.Ordinal);
        Assert.Contains("did not spawn an explore subagent", Reasons(outcome, "k"), StringComparison.Ordinal);
        Assert.Contains("did not reach Completed", Reasons(outcome, "l"), StringComparison.Ordinal);
        Assert.Contains("stale", Evidence(outcome, "l"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("did not call web_fetch", Reasons(outcome, "m"), StringComparison.Ordinal);
        Assert.All(outcome.Results.Where(static result => result.Id is "g" or "h" or "k" or "l" or "m"), static result => Assert.Equal(Verdict.Fail, result.Verdict));
        Assert.DoesNotContain("STOPPED", _output.ToString(), StringComparison.Ordinal);
    }

    private static string Dump(GateOutcome outcome) =>
        string.Join("\n", outcome.Results.Select(static result => $"{result.Id} {result.Verdict}: {string.Join("; ", result.Reasons)}\n    " + string.Join("\n    ", result.Evidence)));

    private static string Reasons(GateOutcome outcome, string id) => string.Join("\n", outcome.Results.Single(result => string.Equals(result.Id, id, StringComparison.Ordinal)).Reasons);

    private static string Evidence(GateOutcome outcome, string id) => string.Join("\n", outcome.Results.Single(result => string.Equals(result.Id, id, StringComparison.Ordinal)).Evidence);

    private async Task<GateOutcome> RunAsync(ScriptedModel model)
    {
        _server.Respond(model.Respond);
        await using HostBench bench = await KeyedAsync();
        GateSettings settings = GuardRailTests.Settings() with { Budget = GateLimits.ExtendedBudgetCap, MaxRequests = GateLimits.ExtendedDefaultMaxRequests, DataDirectory = bench.Options.DataDirectory, Extended = true };
        var rig = new GateRig(_resolver, new FixtureConnector(_server), ProbeToolchain.Directory, TimeProvider.System, Offline: true, new LoopbackConnector(_web), bench.Containers);
        GateOutcome outcome = await SmokeGate.RunAsync(settings, rig, _output, Ct);

        // The run's records, before the bench takes its folder away: nothing of the key, and the small-window profile taken out again.
        Assert.DoesNotContain(Canary, await File.ReadAllTextAsync(outcome.TranscriptPath!, Ct), StringComparison.Ordinal);
        Assert.DoesNotContain(GateLimits.SmallWindowProfile, await File.ReadAllTextAsync(Path.Combine(bench.Options.DataDirectory, "providers.json"), Ct), StringComparison.Ordinal);
        return outcome;
    }

    private static async Task<HostBench> KeyedAsync()
    {
        HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        SecretStatusBody set = await owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", "anthropic", Encoding.UTF8.GetBytes(Canary)));
        Assert.True(set.Present);
        await bench.StopAsync();
        return bench;
    }
}
