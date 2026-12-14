using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Host.Tests.Support;
using Ag1.Journal;
using Ag1.Testing.Providers;
using Ag1.Testing.Secrets;

namespace Ag1.Host.Tests.Providers.EndToEnd;

/// <summary>
/// AC-5.12's first half (plan revision 68, design notes C6): the P3 milestone through the
/// real Host, with each real adapter talking to a loopback fixture server that replays the committed
/// <c>end-to-end/first-turn</c> streams. The turn reads, runs an approved command and writes <c>NOTES.md</c> through real
/// containers, ends with the model's text, and its journal verifies. The remote profile runs online, through every check
/// of the provider egress, with its key from the vault; the local one runs offline with the fixture server registered.
/// </summary>
public sealed class FirstTurnTests : IAsyncDisposable
{
    private const string Canary = "canary-key-11b-0123456789abcdef";
    private readonly FixtureServer _server = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task With_the_Anthropic_adapter_the_first_turn_runs_through_real_containers()
    {
        FixtureConnector connector = new(_server);
        var resolver = new ScriptedResolver();
        foreach (IReadOnlyList<Ag1.Contracts.Model.ModelEvent> _ in FirstTurnScript.Answers)
        {
            resolver.Answer("api.anthropic.com", "93.184.215.14");
        }

        var vault = new InMemoryVault(Redactor.Shared);
        vault.Set("anthropic", Canary);

        FixtureRequest[] sent = await RunAsync(ProviderProtocol.Anthropic, offline: false, new ProviderComposition(ProviderProfile.AnthropicDefault, resolver, connector, vault, []));

        Assert.All(sent, static request => Assert.Equal(("POST", "/v1/messages", Canary, "2026-10-21"), (request.Method, request.Target, request.Header("x-api-key"), request.Header("anthropic-version"))));
        Assert.Equal(sent.Length, connector.Connections);
        Assert.Equal(Enumerable.Repeat("api.anthropic.com", sent.Length), resolver.Asked, StringComparer.Ordinal);
    }

    [Fact]
    public async Task With_the_local_adapter_offline_the_first_turn_runs_through_real_containers()
    {
        ProviderProfile local = ProviderProfile.LocalDefault with { BaseUrl = new Uri(_server.Origin) };

        FixtureRequest[] sent = await RunAsync(ProviderProtocol.OpenAiCompat, offline: true, new ProviderComposition(local, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [_server.Origin]));

        // The window was asked at the session's start (plan revision 121, C20), then the tokenizer, from the user's message,
        // and both answered 404 (AC-5.15's heuristic path).
        Assert.Equal(["/props", "/tokenize"], _server.Requests.Take(2).Select(static request => request.Target), StringComparer.Ordinal);
        Assert.All(sent, static request =>
        {
            Assert.Equal(("POST", "/v1/chat/completions"), (request.Method, request.Target));
            Assert.Null(request.Header("Authorization"));
            using JsonDocument body = JsonDocument.Parse(request.Body);
            Assert.Equal("local", body.RootElement.GetProperty("model").GetString());
            Assert.True(body.RootElement.GetProperty("cache_prompt").GetBoolean());
        });
    }

    /// <summary>Runs the milestone with <paramref name="providers"/>; returns the model requests the server saw.</summary>
    private async Task<FixtureRequest[]> RunAsync(ProviderProtocol protocol, bool offline, ProviderComposition providers)
    {
        _server.Respond(EndToEndFixtures.Responder(protocol, FirstTurnScript.Name));
        await using HostBench bench = await HostBench.StartAsync(offline: offline, providers: providers);
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "alpha\nbeta\n", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceGrant workspace = await bench.GrantAsync(root);

        // Locked down since the access levels of 2026-12-03: the milestone counts the questions for the command and the write, and
        // its recorded requests carry that level's words.
        await owner.SetModeAsync("locked-down");
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Write the notes into NOTES.md.");

        Assert.Equal((TurnOutcome.EndTurn, 4, FirstTurnScript.Answer, false, null), (result.Outcome, result.Requests, result.FinalText, result.BlockedOnApproval, result.ErrorCode));
        Assert.Equal(FirstTurnScript.Notes, await File.ReadAllTextAsync(Path.Combine(root, "NOTES.md"), Ct));
        // The change to Locked down was itself asked about (a policy.set); the turn's own questions are the operations'.
        Assert.Equal(["shell", "write"], owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Where(static shown => string.Equals(shown.Subject, ApprovalSubjects.Operation, StringComparison.Ordinal)).Select(static shown => shown.Tool), StringComparer.Ordinal);
        Assert.All(await owner.Answers, static answer => Assert.True(answer.Accepted));

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal(2, events.OfType<ApprovalConsumed>().Count());
        Assert.Equal([ContainmentTier.ReadOnly, ContainmentTier.Write], events.OfType<ContainmentLaunched>().Where(launched => launched.SessionId == session.SessionId).Select(static launched => launched.Tier));
        JournalVerification verified = SqliteJournal.Verify(bench.Options.JournalDirectory, Ct);
        Assert.True(verified.IsValid, verified.Detail);

        // One request per answer, each carrying the result of the call before it.
        FixtureRequest[] sent = [.. _server.Requests.Where(static request => request.Target is not ("/tokenize" or "/props"))];
        Assert.Equal(FirstTurnScript.Answers.Count, sent.Length);
        for (int index = 1; index < sent.Length; index++)
        {
            string id = "call_" + index.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
            Assert.Contains(id, System.Text.Encoding.UTF8.GetString(sent[index].Body.Span), StringComparison.Ordinal);
        }

        return sent;
    }
}
