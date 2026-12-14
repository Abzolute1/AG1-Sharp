using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Keys;

/// <summary>
/// Open a chat and write (provider setup of 2026-12-03): a model server on this PC is found by the Host itself, with no file, variable or
/// key; it is listed "on this PC" with the context it loaded and the levels it reports, becomes the default of new sessions, and its
/// session's level reaches the wire in the member the catalog names, a level it lacks refused. With nothing set up at all the Host starts
/// without an error and a turn says in one sentence how to add a provider.
/// </summary>
public sealed class LocalModelTests : IAsyncDisposable
{
    private readonly FixtureServer _server = new();

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task A_server_on_this_PC_is_found_without_setup_becomes_the_default_and_its_level_reaches_the_wire()
    {
        _server.Respond(Llama);
        await using HostBench bench = await HostBench.StartAsync(providers: new ProviderComposition(null, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [_server.Origin], Detect: [new("llamacpp", _server.Origin)]));
        TestClient owner = await bench.ConnectAsync();
        string id = "local-llamacpp-" + _server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

        ProviderListBody providers = await owner.CallAsync<EmptyBody, ProviderListBody>(UiMethods.ProviderList, new EmptyBody());
        ModelListBody models = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody());
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);
        TurnResultBody first = await owner.PromptAsync(session.SessionId, "Say hello.");
        ModelListBody lowered = await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody(id, session.SessionId, "low"));
        TurnResultBody second = await owner.PromptAsync(session.SessionId, "Again.");
        HostCallException notALevel = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody(id, session.SessionId, "max")));
        ModelListBody hidden = await owner.CallAsync<ModelShowBody, ModelListBody>(UiMethods.ModelShow, new ModelShowBody(id, Shown: false));
        ProviderListBody after = await owner.CallAsync<EmptyBody, ProviderListBody>(UiMethods.ProviderList, new EmptyBody());

        ProviderBody local = Assert.Single(providers.Providers, static provider => string.Equals(provider.Kind, ProviderWords.Local, StringComparison.Ordinal));
        Assert.Equal((id, true, false, "llama.cpp on this PC"), (local.Id, local.Connected, local.Tested, local.DisplayName));
        ModelInfoBody served = Assert.Single(local.Models);
        Assert.Equal((id, 65_536, true, true), (served.Id, served.ContextWindow, served.Reasoning.Controllable, served.Pricing?.Free));
        Assert.Equal(["none", "low", "medium", "high"], served.Reasoning.Levels.Select(static level => level.Value), StringComparer.Ordinal);
        Assert.Contains("Qwen 3.6", served.DisplayName, StringComparison.Ordinal);
        Assert.Equal((id, id, "high"), (models.Default, models.InUse, models.Effort));
        Assert.Equal(("Hello from llama.", "Hello from llama."), (first.FinalText, second.FinalText));
        Assert.Equal("low", lowered.Effort);
        Assert.Equal(ErrorCodes.TextMalformed.Value, notALevel.Code);
        Assert.Contains("low, medium, high", notALevel.Message, StringComparison.Ordinal);
        Assert.Contains(hidden.Models!, model => string.Equals(model.Id, id, StringComparison.Ordinal) && !model.Shown);
        Assert.True(Assert.Single(after.Providers, static provider => string.Equals(provider.Kind, ProviderWords.Local, StringComparison.Ordinal)).Tested);

        JsonElement[] chats = [.. _server.Requests.Where(static seen => seen.Target.StartsWith("/v1/chat/completions", StringComparison.Ordinal)).Select(static seen => JsonDocument.Parse(seen.Body).RootElement.Clone())];
        Assert.Equal(2, chats.Length);
        Assert.Equal(("local", "high"), (chats[0].GetProperty("model").GetString(), chats[0].GetProperty("reasoning_effort").GetString()));
        Assert.Equal("low", chats[1].GetProperty("reasoning_effort").GetString());
        Assert.All(_server.Requests.Where(static seen => !seen.Target.StartsWith("/v1/chat/completions", StringComparison.Ordinal) && !seen.Target.StartsWith("/tokenize", StringComparison.Ordinal)), static seen => Assert.Equal("GET", seen.Method));

        // Each request's level is journaled by its name with the request's parts.
        Assert.Equal([ModelEffort.High, ModelEffort.Low], (await bench.EventsAsync()).OfType<ContextCompiled>().Select(static compiled => compiled.Parts!.Effort));
    }

    [Fact]
    public async Task With_nothing_set_up_the_Host_starts_and_a_turn_says_in_one_sentence_how_to_add_a_provider()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();

        ModelListBody models = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody());
        ProviderListBody providers = await owner.CallAsync<EmptyBody, ProviderListBody>(UiMethods.ProviderList, new EmptyBody());
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);
        TurnResultBody turn = await owner.PromptAsync(session.SessionId, "Hello?");

        Assert.Equal((null, null), (models.Default, models.InUse));
        Assert.All(models.Models!, static model => Assert.False(model.Available));
        Assert.All(providers.Providers, static provider => Assert.False(provider.Connected && string.Equals(provider.Kind, ProviderWords.Cloud, StringComparison.Ordinal)));
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderUnavailable.Value), (turn.Outcome, turn.ErrorCode));
        Assert.Contains("add a provider's key", turn.ErrorMessage, StringComparison.Ordinal);
        Assert.Single(turn.ErrorMessage!.Split(". ", StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// The fixture's llama.cpp: a model named by its file, the context it loaded and the levels its template has, and an answer to a chat.
    /// </summary>
    private static FixtureAnswer Llama(FixtureRequest seen) => seen.Target switch
    {
        "/v1/models" => FixtureAnswer.Text(200, """{"object":"list","data":[{"id":"C:\\models\\Qwen 3.6 35B.gguf","object":"model"}]}"""),
        "/props" => FixtureAnswer.Text(200, """{"default_generation_settings":{"n_ctx":65536},"chat_template_caps":{"reasoning_effort_levels":["none","low","medium","high"]}}"""),
        "/v1/chat/completions" => FixtureAnswer.EventStream(
            "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Hello from llama.\"},\"finish_reason\":null}]}\n\n",
            "data: {\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":3}}\n\n",
            "data: [DONE]\n\n"),
        _ => FixtureAnswer.Text(404, "not found"),
    };
}
