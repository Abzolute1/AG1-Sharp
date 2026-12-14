using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Choice;

/// <summary>
/// The choice of model as a feature (audit 2026-12-02, P1): the owner adds a profile of their own and it is kept in
/// <c>providers.json</c>; the owner chooses the model of new sessions and of one session, which takes it from its next turn on with
/// the Host running, its history compiled again under the new configuration key; an automation connection lists and never chooses;
/// a store the owner broke is reported, never overwritten; the choice and effort travel with each request (P11).
/// </summary>
public sealed class ModelChoiceTests : IAsyncDisposable
{
    private readonly FixtureServer _first = new();
    private readonly FixtureServer _second = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        await _first.DisposeAsync();
        await _second.DisposeAsync();
    }

    [Fact]
    public async Task A_session_switched_to_another_model_takes_it_at_its_next_turn_without_a_restart()
    {
        Serve(_first, "Hello from the first.");
        Serve(_second, "Hello from the second.");
        ProviderProfile first = ProviderProfile.LocalDefault with { Id = "first", BaseUrl = new Uri(_first.Origin), Model = "first-model" };
        await using HostBench bench = await HostBench.StartAsync(providers: new ProviderComposition(first, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [_first.Origin, _second.Origin]));
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);

        TurnResultBody before = await owner.PromptAsync(session.SessionId, "Say hello.");
        ModelListBody added = await owner.CallAsync<ModelAddBody, ModelListBody>(UiMethods.ModelAdd, new ModelAddBody("second", ModelProtocols.OpenAiCompat, new Uri(_second.Origin), "second-model", 100_000, 8_000, ModelNetworks.Local, Effort: "low"));
        ModelListBody switched = await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("second", session.SessionId, "max"));
        TurnResultBody after = await owner.PromptAsync(session.SessionId, "Say hello again.");
        SessionInfoBody fresh = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);
        ModelListBody freshModel = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody(fresh.SessionId));

        Assert.Equal(("Hello from the first.", "Hello from the second."), (before.FinalText, after.FinalText));
        Assert.Contains(added.Profiles, static profile => profile is { Id: "second", Local: true, Effort: "low", BuiltIn: null });
        Assert.Equal(("second", "max", session.SessionId), (switched.InUse, switched.Effort, switched.SessionId));
        Assert.Equal("first", freshModel.InUse);
        Assert.Equal(["first-model"], ChatModels(_first));
        Assert.Equal(["second-model"], ChatModels(_second));

        // The second turn's history was compiled again under the new key (CV-1): a rebase for the changed configuration.
        IReadOnlyList<JournalEventBody> events = await ReadAllAsync(owner);
        Assert.Contains(events, static one => string.Equals(one.Type, EventTypes.ContextRebased, StringComparison.Ordinal) && string.Equals(one.Payload.GetProperty("reason").GetString(), "ConfigurationChanged", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_owner_s_profile_is_kept_in_providers_json_and_its_choice_as_the_default_of_new_sessions()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();

        ModelListBody none = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody());
        ModelListBody added = await owner.CallAsync<ModelAddBody, ModelListBody>(UiMethods.ModelAdd, new ModelAddBody("lan-qwen", ModelProtocols.OpenAiCompat, new Uri("http://192.168.1.20:8080"), "qwen3.6-35b-a3b", 131_072, 32_768, ModelNetworks.Private, SecretRef: "lan-box", MakeDefault: true));
        ModelListBody chosen = await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("claude-sonnet-5-5"));

        Assert.Equal((null, null), (none.InUse, none.Default));
        Assert.Equal(("lan-qwen", "lan-qwen", "high"), (added.InUse, added.Default, added.Effort));
        Assert.Contains(added.Profiles, static profile => profile is { Id: "lan-qwen", Private: true, Local: false, NeedsKey: true, Origin: "http://192.168.1.20:8080" });
        Assert.Equal(("claude-sonnet-5-5", "claude-sonnet-5-5"), (chosen.InUse, chosen.Default));
        Assert.DoesNotContain("lan-box", IpcBody.Encode(added).GetRawText(), StringComparison.Ordinal);

        using JsonDocument stored = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(bench.Options.DataDirectory, "providers.json"), Ct));
        Assert.Equal("claude-sonnet-5-5", stored.RootElement.GetProperty("default").GetString());
        JsonElement profile = Assert.Single(stored.RootElement.GetProperty("profiles").EnumerateArray());
        Assert.Equal(("lan-qwen", "private", "lan-box", "http://192.168.1.20:8080"), (profile.GetProperty("id").GetString(), profile.GetProperty("network").GetString(), profile.GetProperty("secretRef").GetString(), profile.GetProperty("baseUrl").GetString()));

        ModelListBody removed = await owner.CallAsync<ModelRemoveBody, ModelListBody>(UiMethods.ModelRemove, new ModelRemoveBody("lan-qwen"));
        Assert.DoesNotContain(removed.Profiles, static one => string.Equals(one.Id, "lan-qwen", StringComparison.Ordinal));
        Assert.Equal("claude-sonnet-5-5", removed.Default);
    }

    [Fact]
    public async Task An_automation_connection_lists_the_models_and_never_chooses_adds_or_removes_one()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        string[] codes =
        [
            (await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("anthropic")))).Code,
            (await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<ModelAddBody, ModelListBody>(UiMethods.ModelAdd, new ModelAddBody("x", ModelProtocols.OpenAiCompat, new Uri("http://127.0.0.1:9"), "x", 4_096, 1_024, ModelNetworks.Local)))).Code,
            (await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<ModelRemoveBody, ModelListBody>(UiMethods.ModelRemove, new ModelRemoveBody("x")))).Code,
        ];

        Assert.All(codes, static code => Assert.Equal(ErrorCodes.RoleNotPermitted.Value, code));
        Assert.NotEmpty((await automation.CallAsync<EmptyBody, ModelListBody>(UiMethods.ModelList, new EmptyBody())).Profiles);
        Assert.False(File.Exists(Path.Combine(bench.Options.DataDirectory, "providers.json")));
    }

    [Fact]
    public async Task What_is_not_a_profile_an_effort_or_a_session_is_refused_and_changes_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();

        string[] codes =
        [
            // A public endpoint is https on 443; a key reference is a vault name; an effort is a word there is; a profile is one there is.
            (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ModelAddBody, ModelListBody>(UiMethods.ModelAdd, new ModelAddBody("plain", ModelProtocols.OpenAiCompat, new Uri("http://api.example.com"), "m", 8_192, 1_024)))).Code,
            (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ModelAddBody, ModelListBody>(UiMethods.ModelAdd, new ModelAddBody("odd", ModelProtocols.OpenAiCompat, new Uri("https://api.example.com"), "m", 8_192, 1_024, SecretRef: "Not A Name")))).Code,
            (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ModelAddBody, ModelListBody>(UiMethods.ModelAdd, new ModelAddBody("odd", ModelProtocols.OpenAiCompat, new Uri("https://api.example.com"), "m", 8_192, 1_024, Effort: "ultra")))).Code,
            (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("no-such-model")))).Code,
            (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ModelRemoveBody, ModelListBody>(UiMethods.ModelRemove, new ModelRemoveBody("anthropic")))).Code,
        ];

        Assert.Equal(
            [ErrorCodes.ProviderProfileInvalid.Value, ErrorCodes.ProviderProfileInvalid.Value, ErrorCodes.ProviderProfileInvalid.Value, ErrorCodes.EntityNotFound.Value, ErrorCodes.EntityNotFound.Value],
            codes);
        Assert.False(File.Exists(Path.Combine(bench.Options.DataDirectory, "providers.json")));
    }

    [Fact]
    public async Task A_store_the_owner_broke_is_reported_and_never_overwritten()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string path = Path.Combine(bench.Options.DataDirectory, "providers.json");
        const string Broken = "{ \"version\": 1, \"profiles\": [ { \"id\": \"mine\", \"protocl\": \"openAiCompat\" } ] }";
        await File.WriteAllTextAsync(path, Broken, Ct);
        TestClient owner = await bench.ConnectAsync();

        ModelListBody listed = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody());
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("anthropic")));

        Assert.Contains("providers.json", listed.Problem, StringComparison.Ordinal);
        Assert.Contains(listed.Profiles, static profile => string.Equals(profile.Id, "anthropic", StringComparison.Ordinal));
        Assert.Equal(ErrorCodes.ProviderProfileInvalid.Value, refused.Code);
        Assert.Equal(Broken, await File.ReadAllTextAsync(path, Ct));
    }

    /// <summary>Answers the window and tokenizer questions as a server that has neither, and a chat request with <paramref name="text"/>.</summary>
    private static void Serve(FixtureServer server, string text) => server.Respond(seen => seen.Target.StartsWith("/v1/chat/completions", StringComparison.Ordinal)
        ? FixtureAnswer.EventStream(
            "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"" + text + "\"},\"finish_reason\":null}]}\n\n",
            "data: {\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":3}}\n\n",
            "data: [DONE]\n\n")
        : FixtureAnswer.Text(404, "not found"));

    /// <summary>The model each chat request to <paramref name="server"/> named.</summary>
    private static string?[] ChatModels(FixtureServer server) => [.. server.Requests
        .Where(static seen => seen.Target.StartsWith("/v1/chat/completions", StringComparison.Ordinal))
        .Select(static seen =>
        {
            using JsonDocument body = JsonDocument.Parse(seen.Body);
            return body.RootElement.GetProperty("model").GetString();
        })];

    private static async Task<IReadOnlyList<JournalEventBody>> ReadAllAsync(TestClient client)
    {
        JournalReadResultBody read = await client.CallAsync<JournalReadBody, JournalReadResultBody>(UiMethods.JournalRead, new JournalReadBody(1, 1_024));
        return read.Events;
    }
}
