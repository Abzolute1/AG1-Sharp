using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Kernel.Context;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Providers.Anthropic;
using Ag1.Providers.OpenAi;
using Ag1.Testing.Providers;
using Ag1.Testing.Secrets;

namespace Ag1.Scenarios.Tests.Providers.Cache;

/// <summary>
/// AC-5.14 (plan revisions 65 and 68, design notes C7): for each protocol, a 40-request
/// scripted session on the Kernel bench, 39 tool rounds of <c>read</c> and then an answer, with the real adapter sending
/// through the Host's provider egress to a loopback fixture server that reports cached input in every answer. The server
/// sees each body's head and history as a byte prefix of the next body's, once Anthropic's two breakpoint markers are
/// taken out, and the session journals no rebase; every Anthropic body has exactly two breakpoints, on the last tool and
/// on the history's last block, with the tail after the second; every local body asks the server to keep its prompt;
/// and each answer's cached input is journaled with it, in <c>turn.model_responded.cachedInputTokens</c>. With project instructions
/// (2026-12-10) the same holds, and they stand after the fixed system prompt: a second system block, or the end of the one system message.
/// </summary>
public sealed class CacheSessionTests : IAsyncDisposable
{
    private const int Requests = 40;
    private const string Canary = "canary-key-11c-0123456789abcdef";
    private const string Marker = ",\"cache_control\":{\"type\":\"ephemeral\"}";
    private readonly FixtureServer _server = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task With_the_Anthropic_adapter_each_head_and_history_is_a_prefix_of_the_next_and_two_breakpoints_stand_before_the_tail()
    {
        var resolver = new ScriptedResolver();
        for (int request = 0; request < Requests; request++)
        {
            resolver.Answer("api.anthropic.com", "93.184.215.14");
        }

        var vault = new InMemoryVault(Redactor.Shared);
        vault.Set("anthropic", Canary);
        var egress = new ProviderEgress(resolver, new FixtureConnector(_server), vault, Redactor.Shared, TimeProvider.System, offline: false, []);

        string[] bodies = await RunAsync(ProviderProtocol.Anthropic, ProviderProfile.AnthropicDefault, new AnthropicProvider(egress, TimeProvider.System));

        Assert.All(bodies, static body =>
        {
            Assert.Equal(2, Occurrences(body, "\"cache_control\""));
            using JsonDocument parsed = JsonDocument.Parse(body);
            Assert.True(parsed.RootElement.GetProperty("tools").EnumerateArray().Last().TryGetProperty("cache_control", out _));
            JsonElement[] blocks = [.. parsed.RootElement.GetProperty("messages").EnumerateArray().SelectMany(static message => message.GetProperty("content").EnumerateArray())];
            Assert.Equal("text", blocks[^1].GetProperty("type").GetString());
            Assert.False(blocks[^1].TryGetProperty("cache_control", out _));
            Assert.True(blocks[^2].TryGetProperty("cache_control", out _));
        });
    }

    [Fact]
    public async Task With_the_local_adapter_each_head_and_history_is_a_prefix_of_the_next_and_every_body_keeps_its_prompt()
    {
        ProviderProfile local = ProviderProfile.LocalDefault with { BaseUrl = new Uri(_server.Origin) };
        var egress = new ProviderEgress(new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), Redactor.Shared, TimeProvider.System, offline: true, [_server.Origin]);

        string[] bodies = await RunAsync(ProviderProtocol.OpenAiCompat, local, new OpenAiCompatProvider(egress, TimeProvider.System));

        Assert.All(bodies, static body =>
        {
            using JsonDocument parsed = JsonDocument.Parse(body);
            Assert.True(parsed.RootElement.GetProperty("cache_prompt").GetBoolean());
            Assert.Equal("user", parsed.RootElement.GetProperty("messages").EnumerateArray().Last().GetProperty("role").GetString());
        });
    }

    [Fact]
    public async Task With_project_instructions_the_Anthropic_head_keeps_its_prefix_and_breakpoints_and_sends_them_after_the_system_prompt()
    {
        var resolver = new ScriptedResolver();
        for (int request = 0; request < Requests; request++)
        {
            resolver.Answer("api.anthropic.com", "93.184.215.14");
        }

        var vault = new InMemoryVault(Redactor.Shared);
        vault.Set("anthropic", Canary);
        var egress = new ProviderEgress(resolver, new FixtureConnector(_server), vault, Redactor.Shared, TimeProvider.System, offline: false, []);

        string[] bodies = await RunAsync(ProviderProtocol.Anthropic, ProviderProfile.AnthropicDefault, new AnthropicProvider(egress, TimeProvider.System), Instructions);

        Assert.All(bodies, static body =>
        {
            Assert.Equal(2, Occurrences(body, "\"cache_control\""));
            using JsonDocument parsed = JsonDocument.Parse(body);
            JsonElement[] system = [.. parsed.RootElement.GetProperty("system").EnumerateArray()];
            Assert.Equal(2, system.Length);
            Assert.StartsWith("<project-instructions>\n", system[1].GetProperty("text").GetString(), StringComparison.Ordinal);
            Assert.DoesNotContain("project-instructions", system[0].GetProperty("text").GetString(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task With_project_instructions_the_local_head_keeps_its_prefix_with_them_in_its_one_system_message()
    {
        ProviderProfile local = ProviderProfile.LocalDefault with { BaseUrl = new Uri(_server.Origin) };
        var egress = new ProviderEgress(new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), Redactor.Shared, TimeProvider.System, offline: true, [_server.Origin]);

        string[] bodies = await RunAsync(ProviderProtocol.OpenAiCompat, local, new OpenAiCompatProvider(egress, TimeProvider.System), Instructions);

        Assert.All(bodies, static body =>
        {
            using JsonDocument parsed = JsonDocument.Parse(body);
            JsonElement[] system = [.. parsed.RootElement.GetProperty("messages").EnumerateArray().Where(static message => message.GetProperty("role").GetString() is "system")];
            Assert.Single(system);
            Assert.EndsWith("\n\n" + Instructions.Framed(), system[0].GetProperty("content").GetString(), StringComparison.Ordinal);
        });
    }

    /// <summary>A small AGENTS.md, as the Host would read it.</summary>
    private static ProjectInstructions Instructions =>
        ProjectInstructions.From("AGENTS.md", "Use pnpm.\nRun the tests before you say you are done.\n"u8, 53, out _)!;

    /// <summary>Runs the session with <paramref name="adapter"/>; returns the bodies the server saw, in order.</summary>
    private async Task<string[]> RunAsync(ProviderProtocol protocol, ProviderProfile profile, IModelProvider<ModelRequest, ModelEvent> adapter, ProjectInstructions? instructions = null)
    {
        IReadOnlyList<ModelEvent>[] answers = [.. Enumerable.Range(1, Requests).Select(Answer)];
        int next = 0;
        _server.Respond(_ => FixtureAnswer.EventStream(SseScript.For(protocol, answers[Interlocked.Increment(ref next) - 1], "a-model")));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { Provider = profile, Instructions = instructions };
        bench.ModelOverride = adapter;
        for (int note = 1; note < Requests; note++)
        {
            bench.Tools.Files[Note(note)] = string.Create(CultureInfo.InvariantCulture, $"Note {note}: nothing new.\n");
        }

        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Read each note in turn.", Ct);

        Assert.Equal((TurnOutcome.EndTurn, Requests, "Read them all."), (result.Outcome, result.Requests, result.FinalText));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<ContextRebased>());
        Assert.Equal(Enumerable.Range(1, Requests).Select(static request => request == 1 ? (int?)null : Cached(request)), events.OfType<TurnModelResponded>().Select(static responded => responded.CachedInputTokens));

        string[] bodies = [.. _server.Requests.Select(static request => Encoding.UTF8.GetString(request.Body.Span))];
        Assert.Equal(Requests, bodies.Length);
        for (int request = 0; request + 1 < Requests; request++)
        {
            string head = HeadAndHistory(protocol, bodies[request].Replace(Marker, string.Empty, StringComparison.Ordinal));
            Assert.StartsWith(head, bodies[request + 1].Replace(Marker, string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        }

        return bodies;
    }

    /// <summary>
    /// A body without its tail: up to the last text block for Anthropic, where the tail stands after the history's last
    /// block; up to the last user message for the OpenAI-compatible protocol, which is the tail.
    /// </summary>
    private static string HeadAndHistory(ProviderProtocol protocol, string body)
    {
        if (protocol == ProviderProtocol.OpenAiCompat)
        {
            int message = body.LastIndexOf(",{\"role\":\"user\"", StringComparison.Ordinal);
            Assert.True(message > 0, "no tail message");
            return body[..message];
        }

        int block = body.LastIndexOf("{\"type\":\"text\",\"text\":", StringComparison.Ordinal);
        Assert.True(block > 0, "no tail block");
        return body[block - 1] == ',' ? body[..(block - 1)] : body[..body.LastIndexOf(",{\"role\":", block, StringComparison.Ordinal)];
    }

    private static string Note(int note) => string.Create(CultureInfo.InvariantCulture, $"notes/{note:00}.txt");

    private static int Input(int request) => 2_000 + (100 * request);

    private static int Cached(int request) => Input(request - 1);

    private static IReadOnlyList<ModelEvent> Answer(int request)
    {
        var usage = new Usage(Input(request), 20, request == 1 ? 0 : Cached(request));
        if (request == Requests)
        {
            return [new TextDelta("Read them all."), usage, new Stop(StopReason.EndTurn)];
        }

        string id = string.Create(CultureInfo.InvariantCulture, $"call_{request:00}");
        return [new ToolCallStart(id, "read"), new ToolCallArgsDelta(id, "{\"path\":\"" + Note(request) + "\"}"), new ToolCallEnd(id), usage, new Stop(StopReason.ToolUse)];
    }

    private static int Occurrences(string text, string part)
    {
        int count = 0;
        for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
