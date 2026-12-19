using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Host.Tests.Support;
using Ag1.Journal;
using Ag1.Testing.Providers;
using Ag1.Testing.Secrets;

namespace Ag1.Host.Tests.Providers.EndToEnd;

/// <summary>
/// EX-A7. One durable session, 300 owner prompts, two wire formats, three complete Host
/// restarts and one intentional model change. All model traffic stays on loopback.
/// </summary>
public sealed class CacheContinuityTests
{
    private const int Turns = 300;
    private const int SwitchAfter = Turns / 2;
    private const string Breakpoint = ",\"cache_control\":{\"type\":\"ephemeral\"}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Both_adapters_keep_the_history_across_three_restarts_and_rebase_only_on_model_change()
    {
        await using var server = new FixtureServer();
        var resolver = new ScriptedResolver();
        for (int round = 0; round < Turns; round++)
        {
            resolver.Answer("api.anthropic.com", "93.184.215.14");
        }

        var vault = new InMemoryVault(Redactor.Shared);
        vault.Set("anthropic", "test-only-cache-continuity");
        ProviderProfile first = ProviderProfile.AnthropicDefault;
        var connector = new FixtureConnector(server);
        int responses = 0;
        server.Respond(request => request.Target switch
        {
            "/v1/messages" => Response(ProviderProtocol.Anthropic, first.Model, Interlocked.Increment(ref responses)),
            "/v1/chat/completions" => Response(ProviderProtocol.OpenAiCompat, "second-model", Interlocked.Increment(ref responses)),
            _ => FixtureAnswer.Text(404, "not found"),
        });

        await using HostBench bench = await HostBench.StartAsync(offline: false, providers: new ProviderComposition(first, resolver, connector, vault, [server.Origin]));
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody folder = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(folder.WorkspaceId, transcript: null);

        for (int index = 0; index < Turns; index++)
        {
            if (index is 65 or 128 or 238)
            {
                await bench.RestartAsync();
                owner = await bench.ConnectAsync();
                _ = await owner.CallAsync<SessionRefBody, SessionInfoBody>(UiMethods.SessionResume, new SessionRefBody(session.SessionId));
            }

            if (index == SwitchAfter)
            {
                var next = new ModelAddBody("second", ModelProtocols.OpenAiCompat, new Uri(server.Origin), "second-model", 200_000, 8_192, ModelNetworks.Local);
                _ = await owner.CallAsync<ModelAddBody, ModelListBody>(UiMethods.ModelAdd, next);
                ModelListBody changed = await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("second", session.SessionId));
                Assert.Equal("second", changed.InUse);
            }

            TurnResultBody result = await owner.PromptAsync(session.SessionId, Prompt(index + 1));
            Assert.True(string.Equals(Answer(index + 1), result.FinalText, StringComparison.Ordinal), string.Create(CultureInfo.InvariantCulture, $"Turn {index + 1}: {result.Outcome}, {result.ErrorCode}"));
        }

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        ContextCompiled[] compiled = [.. events.OfType<ContextCompiled>()];
        Assert.Equal(Turns, compiled.Length);
        ContextRebased rebase = Assert.Single(events.OfType<ContextRebased>());
        Assert.Equal(RebaseReason.ConfigurationChanged, rebase.Reason);
        Assert.Equal(compiled[SwitchAfter].TurnId, rebase.TurnId);
        CheckRequests(server.Requests, first.Model);
        JournalVerification verified = SqliteJournal.Verify(bench.Options.JournalDirectory, Ct);
        Assert.True(verified.IsValid, verified.Detail);
    }

    private static FixtureAnswer Response(ProviderProtocol protocol, string model, int turn)
    {
        var usage = new Usage(8_000 + (turn * 45), 8);
        return FixtureAnswer.EventStream(SseScript.For(protocol, [new TextDelta(Answer(turn)), usage, new Stop(StopReason.EndTurn)], model));
    }

    private static string Prompt(int turn) => string.Create(CultureInfo.InvariantCulture, $"Remember note {turn:D3}.");
    private static string Answer(int turn) => string.Create(CultureInfo.InvariantCulture, $"Recorded note {turn:D3}.");

    private static void CheckRequests(IReadOnlyList<FixtureRequest> all, string model)
    {
        FixtureRequest[] requests = [.. all.Where(static request => request.Target is "/v1/messages" or "/v1/chat/completions")];
        Assert.Equal(Turns, requests.Length);
        string? prefix = null;
        for (int index = 0; index < Turns; index++)
        {
            bool first = index < SwitchAfter;
            Assert.Equal(first ? "/v1/messages" : "/v1/chat/completions", requests[index].Target);
            // Only the position of the provider's ephemeral breakpoint can move.
            string wire = Encoding.UTF8.GetString(requests[index].Body.Span).Replace(Breakpoint, string.Empty, StringComparison.Ordinal);
            using JsonDocument parsed = JsonDocument.Parse(wire);
            Assert.Equal(first ? model : "second-model", parsed.RootElement.GetProperty("model").GetString());
            if (prefix is not null && index != SwitchAfter)
            {
                Assert.True(wire.StartsWith(prefix, StringComparison.Ordinal), string.Create(CultureInfo.InvariantCulture, $"Prefix changed at request {index + 1}."));
            }

            // Every owner and assistant text must survive verbatim, including the one
            // cross-protocol rebase. This tests all previous text rather than a sample.
            int cursor = 0;
            for (int past = 1; past <= index; past++)
            {
                cursor = FindAfter(wire, Prompt(past), cursor);
                cursor = FindAfter(wire, Answer(past), cursor);
            }

            int end = FindAfter(wire, Prompt(index + 1), cursor);
            int separator = first ? wire.LastIndexOf("{\"type\":\"text\",\"text\":", StringComparison.Ordinal) : wire.LastIndexOf(",{\"role\":\"user\"", StringComparison.Ordinal);
            Assert.True(separator > end, "The request must end with the live state after the user prompt.");
            prefix = wire[..separator];
        }
    }

    private static int FindAfter(string wire, string text, int cursor)
    {
        int at = wire.IndexOf(text, cursor, StringComparison.Ordinal);
        Assert.True(at >= cursor, "Missing or reordered history at " + text);
        return at + text.Length;
    }
}
