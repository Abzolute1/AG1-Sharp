using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Keys;

/// <summary>
/// A local model whose template names no reasoning "off" rather than "none" (Qwen 4's template takes xhigh, high, low and off, and
/// refuses any other word with an error, 2026-12-04): the harness's "none" is offered for it and sent as "off", every other level it has
/// is sent as it is, and a level it lacks (medium) is refused before any request, so the template never sees a word it would refuse.
/// </summary>
public sealed class OffWordLevelsTests : IAsyncDisposable
{
    private readonly FixtureServer _server = new();

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task None_is_offered_and_sent_as_off_and_a_level_the_template_lacks_is_refused()
    {
        _server.Respond(Llama);
        await using HostBench bench = await HostBench.StartAsync(providers: new ProviderComposition(null, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [_server.Origin], Detect: [new("llamacpp", _server.Origin)]));
        TestClient owner = await bench.ConnectAsync();
        string id = "local-llamacpp-" + _server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

        ModelListBody models = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody());
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);
        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody(id, session.SessionId, "none"));
        await owner.PromptAsync(session.SessionId, "Quick answer.");
        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody(id, session.SessionId, "xhigh"));
        await owner.PromptAsync(session.SessionId, "Think hard.");
        await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody(id, session.SessionId, "medium")));

        ModelInfoBody served = Assert.Single(models.Models!, model => string.Equals(model.Id, id, StringComparison.Ordinal));
        Assert.True(served.Reasoning.Controllable);
        Assert.Equal(["high", "low", "none", "xhigh"], served.Reasoning.Levels.Select(static level => level.Value).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        string?[] sent = [.. _server.Requests
            .Where(static seen => seen.Target.StartsWith("/v1/chat/completions", StringComparison.Ordinal))
            .Select(static seen => JsonDocument.Parse(seen.Body).RootElement.GetProperty("reasoning_effort").GetString())];
        Assert.Equal(["off", "xhigh"], sent);
    }

    /// <summary>The fixture's llama.cpp serving a Qwen 4 file, its template's levels as the server reports them.</summary>
    private static FixtureAnswer Llama(FixtureRequest seen) => seen.Target switch
    {
        "/v1/models" => FixtureAnswer.Text(200, """{"object":"list","data":[{"id":"Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002","object":"model"}]}"""),
        "/props" => FixtureAnswer.Text(200, """{"default_generation_settings":{"n_ctx":131072},"chat_template_caps":{"reasoning_effort_levels":["xhigh","high","low","off"]}}"""),
        "/v1/chat/completions" => FixtureAnswer.EventStream(
            "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Done.\"},\"finish_reason\":null}]}\n\n",
            "data: {\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":1}}\n\n",
            "data: [DONE]\n\n"),
        _ => FixtureAnswer.Text(404, "not found"),
    };
}
