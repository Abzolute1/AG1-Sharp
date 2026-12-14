using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Providers.Anthropic;
using Ag1.Providers.OpenAi;
using Ag1.Scenarios.Tests.Support;
using Ag1.Testing.Providers;
using Ag1.Testing.Secrets;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Scenarios.Tests.Providers.EndToEnd;

/// <summary>
/// AC-5.12's second half (plan revision 68, design notes C6): scenario S1 on the Kernel bench,
/// as S1 runs, with the model being each real adapter. The adapter sends through the Host's provider egress to a loopback
/// fixture server, which replays the committed <c>end-to-end/s1</c> streams. The goal is planned first, a write while it
/// is planned is refused and never sent, and it completes on the receipts its checks gave.
/// </summary>
public sealed class S1Tests : IAsyncDisposable
{
    private const string Canary = "canary-key-11b-s1-0123456789abcdef";
    private readonly FixtureServer _server = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task With_the_Anthropic_adapter_S1_completes_after_its_plan_is_accepted()
    {
        var resolver = new ScriptedResolver();
        foreach (IReadOnlyList<ModelEvent> _ in S1Script.Answers)
        {
            resolver.Answer("api.anthropic.com", "93.184.215.14");
        }

        var vault = new InMemoryVault(Redactor.Shared);
        vault.Set("anthropic", Canary);
        var egress = new ProviderEgress(resolver, new FixtureConnector(_server), vault, Redactor.Shared, TimeProvider.System, offline: false, []);

        FixtureRequest[] sent = await RunAsync(ProviderProtocol.Anthropic, ProviderProfile.AnthropicDefault, new AnthropicProvider(egress, TimeProvider.System));

        Assert.All(sent, static request => Assert.Equal(("/v1/messages", Canary), (request.Target, request.Header("x-api-key"))));
    }

    [Fact]
    public async Task With_the_local_adapter_offline_S1_completes_after_its_plan_is_accepted()
    {
        ProviderProfile local = ProviderProfile.LocalDefault with { BaseUrl = new Uri(_server.Origin) };
        var egress = new ProviderEgress(new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), Redactor.Shared, TimeProvider.System, offline: true, [_server.Origin]);

        FixtureRequest[] sent = await RunAsync(ProviderProtocol.OpenAiCompat, local, new OpenAiCompatProvider(egress, TimeProvider.System));

        Assert.All(sent, static request => Assert.Equal(("/v1/chat/completions", null), (request.Target, request.Header("Authorization"))));
    }

    /// <summary>Runs S1 with <paramref name="adapter"/>; returns the model requests the server saw.</summary>
    private async Task<FixtureRequest[]> RunAsync(ProviderProtocol protocol, ProviderProfile profile, IModelProvider<ModelRequest, ModelEvent> adapter)
    {
        _server.Respond(EndToEndFixtures.Responder(protocol, S1Script.Name));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { Context = ScenarioWindow.Options, Provider = profile };
        bench.ModelOverride = adapter;
        bench.Tools.Environment = CheckBench.Environment("dotnet.exe");
        await bench.SetModeAsync(Ag1.Domain.Policy.SessionMode.Autonomous);
        FixtureWorkspace.Load(bench.Tools);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Make Calc.Add add, so that the tests pass", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<CompactionActivated>());
        GoalStarted goal = Assert.Single(events.OfType<GoalStarted>());
        Assert.Single(events.OfType<GoalCompleted>(), completed => completed.GoalId == goal.GoalId);

        // The write while planned is refused, since write is not shown then (2026-12-10), and never sent; the one write sent comes after
        // the plan's submission.
        Assert.Contains(events.OfType<OpProposed>(), static proposed => proposed.Kind is "write.refused");
        int submitted = Index(events, static payload => payload is GoalPlanSubmitted);
        OpProposed[] writes = [.. events.OfType<OpProposed>().Where(static proposed => proposed.Kind is "write")];
        OpStarted[] started = [.. events.OfType<OpStarted>().Where(start => writes.Any(write => write.OperationId == start.OperationId))];
        Assert.All(started, start => Assert.True(Index(events, payload => ReferenceEquals(payload, start)) > submitted));
        Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "write" && !KernelBench.IsPreview(call));
        Assert.Contains("a + b", bench.Tools.Files["src/Calc.cs"], StringComparison.Ordinal);

        // One request per answer; the completion's request named the receipts of both checks, which filled its evidence.
        FixtureRequest[] sent = [.. _server.Requests];
        Assert.Equal(S1Script.Answers.Count, sent.Length);
        Assert.All(sent, static request => Assert.Equal("POST", request.Method));
        Assert.True(EndToEndFixtures.ReceiptIds(sent[7]).Count >= 2, "the completion's request named fewer than two receipts");
        return sent;
    }
}
