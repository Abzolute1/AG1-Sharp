using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Providers;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Tokens;

/// <summary>
/// AC-5.15's fixture-server part (plan revisions 65 and 68, design notes C8), through the
/// Host with the local profile, which also shows the Host giving a local session the server's tokenizer: a server that
/// answers <c>POST /tokenize</c> seeds the factor from its exact count, journaled as <c>context.calibration_seeded</c>;
/// one that answers 404 leaves the heuristic, journals no seed, and surfaces no error.
/// </summary>
public sealed class SeedTests : IAsyncDisposable
{
    private const string Prompt = "Say hello.";
    private readonly FixtureServer _server = new();

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task A_server_that_answers_tokenize_seeds_the_factor_from_its_exact_count()
    {
        _server.Respond(static request => string.Equals(request.Target, "/tokenize", StringComparison.Ordinal)
            ? FixtureAnswer.Text(200, "{\"tokens\":[" + string.Join(',', Enumerable.Range(1, 37)) + "]}", new KeyValuePair<string, string>("Content-Type", "application/json"))
            : FixtureAnswer.EventStream(Fixture()));

        (TurnResultBody result, IReadOnlyList<EventPayload> events) = await RunAsync();

        Assert.Equal((TurnOutcome.EndTurn, "Hello.", null), (result.Outcome, result.FinalText, result.ErrorCode));
        ContextCalibrationSeeded seeded = Assert.Single(events.OfType<ContextCalibrationSeeded>());
        Assert.Equal(37, seeded.ExactTokens);
        Assert.True(seeded.EstimatedTokens > 0);
        // The session first asks the server its window (plan revision 121, C20), then tokenizes.
        Assert.Equal(("GET", "/props"), (_server.Requests[0].Method, _server.Requests[0].Target));
        FixtureRequest asked = _server.Requests[1];
        Assert.Equal(("POST", "/tokenize"), (asked.Method, asked.Target));
        Assert.Contains(Prompt, Encoding.UTF8.GetString(asked.Body.Span), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_that_answers_404_leaves_the_heuristic_journals_no_seed_and_surfaces_no_error()
    {
        _server.Respond(static request => string.Equals(request.Target, "/tokenize", StringComparison.Ordinal)
            ? FixtureAnswer.Text(404, "not found")
            : FixtureAnswer.EventStream(Fixture()));

        (TurnResultBody result, IReadOnlyList<EventPayload> events) = await RunAsync();

        Assert.Equal((TurnOutcome.EndTurn, "Hello.", null), (result.Outcome, result.FinalText, result.ErrorCode));
        Assert.Empty(events.OfType<ContextCalibrationSeeded>());
        Assert.Equal(["/props", "/tokenize", "/v1/chat/completions"], _server.Requests.Select(static request => request.Target), StringComparer.Ordinal);
    }

    private async Task<(TurnResultBody Result, IReadOnlyList<EventPayload> Events)> RunAsync()
    {
        ProviderProfile local = ProviderProfile.LocalDefault with { BaseUrl = new Uri(_server.Origin) };
        await using HostBench bench = await HostBench.StartAsync(providers: new ProviderComposition(local, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [_server.Origin]));
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);

        TurnResultBody result = await owner.PromptAsync(session.SessionId, Prompt);

        return (result, await bench.EventsAsync());
    }

    private static string Fixture() => File.ReadAllText(RepositoryPaths.Fixture("providers", "openai", "text-simple.sse"));
}
