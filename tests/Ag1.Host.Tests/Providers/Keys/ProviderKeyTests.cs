using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Host.Tests.Support;
using Ag1.Journal;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Keys;

/// <summary>
/// A provider's key, safe and without ceremony (provider setup of 2026-12-03): the owner types it once, the Host checks it with the
/// provider's free models endpoint and stores it in the vault with no second question; the models the key unlocks appear in the picker,
/// with the levels the provider reports, and new sessions take the catalog's preferred one. A key the provider refuses is not stored and
/// the provider's own words say why. An automation connection can neither set, check nor list keys. And no byte the Host sends a client,
/// no event of the journal and no file of its data folder holds a key, good or refused, as UTF-8, UTF-16 or base64.
/// </summary>
public sealed class ProviderKeyTests : IAsyncDisposable
{
    private const string Good = "sk-ant-good-canary-5c1e-0123456789abcdef";
    private const string Bad = "sk-ant-bad-canary-77aa-fedcba9876543210";
    private readonly FixtureServer _server = new();
    private volatile bool _refuseAll;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task Two_servers_on_the_same_origin_keep_separate_models_and_keys_through_restart_and_removal()
    {
        var received = new System.Collections.Concurrent.ConcurrentQueue<(string Target, string? Key)>();
        _server.Respond(request =>
        {
            received.Enqueue((request.Target, request.Header("authorization")));
            return FixtureAnswer.Text(200, """{"data":[{"id":"shared-model"}]}""", new KeyValuePair<string, string>("Content-Type", "application/json"));
        });
        var resolver = new ScriptedResolver();
        for (int i = 0; i < 20; i++)
        {
            resolver.Answer("models.example.com", "93.184.215.14");
        }

        await using HostBench bench = await HostBench.StartAsync(offline: false, providers: new ProviderComposition(null, resolver, new FixtureConnector(_server), Vault: null, []));
        TestClient owner = await bench.ConnectAsync();
        var a = new Uri("https://models.example.com/A/v1");
        var b = new Uri("https://models.example.com/B/v1");
        Task<ProviderBody> SaveAsync(string id, Uri url, string key) => owner.CallAsync<ProviderSetKeyBody, ProviderBody>(
            UiMethods.ProviderSetKey, new ProviderSetKeyBody(id, Encoding.UTF8.GetBytes(key), url));
        ProviderBody first = await SaveAsync(ProviderWords.AddServer, a, Good);
        ProviderBody second = await SaveAsync(ProviderWords.AddServer, b, Bad);
        Assert.NotEqual(first.Id, second.Id, StringComparer.Ordinal);
        string one = Assert.Single(first.Models).Id;
        string two = Assert.Single(second.Models).Id;
        Assert.NotEqual(one, two, StringComparer.Ordinal);
        Assert.NotEqual(first.Models[0].DisplayName, second.Models[0].DisplayName, StringComparer.Ordinal);
        await Assert.ThrowsAsync<HostCallException>(() => SaveAsync(ProviderWords.AddServer, new Uri(a.AbsoluteUri + "/"), Bad));
        await Assert.ThrowsAsync<HostCallException>(() => SaveAsync(first.Id, b, Good));

        await bench.RestartAsync();
        owner = await bench.ConnectAsync();
        Task<ModelListBody> ModelsAsync() => owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody());
        ModelListBody both = await ModelsAsync();
        Assert.Contains(both.Models!, model => string.Equals(model.Id, one, StringComparison.Ordinal) && model.Available);
        Assert.Contains(both.Models!, model => string.Equals(model.Id, two, StringComparison.Ordinal) && model.Available);
        ProviderBody removed = await owner.CallAsync<ProviderRefBody, ProviderBody>(UiMethods.ProviderRemoveKey, new ProviderRefBody(first.Id));
        Assert.False(removed.Connected);
        ModelListBody remaining = await ModelsAsync();
        Assert.DoesNotContain(remaining.Models!, model => string.Equals(model.Id, one, StringComparison.Ordinal) && model.Available);
        Assert.Contains(remaining.Models!, model => string.Equals(model.Id, two, StringComparison.Ordinal) && model.Available);
        ProviderBody checkedAgain = await owner.CallAsync<ProviderRefBody, ProviderBody>(UiMethods.ProviderCheck, new ProviderRefBody(second.Id));
        Assert.Equal(ProviderWords.CheckOk, checkedAgain.Check);
        Assert.Equal(3, received.Count);
        Assert.All(received, request => Assert.Equal("Bearer " + (string.Equals(request.Target, "/A/v1/models", StringComparison.Ordinal) ? Good : Bad), request.Key));
    }

    [Fact]
    public async Task A_key_is_checked_stored_and_unlocks_its_models_and_no_frame_event_or_file_holds_it()
    {
        _server.Respond(Answer);
        var resolver = new ScriptedResolver();
        for (int i = 0; i < 16; i++)
        {
            resolver.Answer("api.anthropic.com", "93.184.215.14");
        }

        await using HostBench bench = await HostBench.StartAsync(offline: false, providers: new ProviderComposition(null, resolver, new FixtureConnector(_server), Vault: null, []));
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await owner.SubscribeAsync();
        var said = new List<string>();

        ModelListBody before = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody());
        ProviderBody stored = await owner.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody("anthropic", Encoding.UTF8.GetBytes("  " + Good + "\n")));
        ModelListBody after = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody());
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody("anthropic", Encoding.UTF8.GetBytes(Bad))));
        ProviderBody kept = await owner.CallAsync<ProviderRefBody, ProviderBody>(UiMethods.ProviderCheck, new ProviderRefBody("anthropic"));
        _refuseAll = true;
        ProviderBody revoked = await owner.CallAsync<ProviderRefBody, ProviderBody>(UiMethods.ProviderCheck, new ProviderRefBody("anthropic"));
        ProviderListBody listed = await owner.CallAsync<EmptyBody, ProviderListBody>(UiMethods.ProviderList, new EmptyBody());
        ProviderBody removed = await owner.CallAsync<ProviderRefBody, ProviderBody>(UiMethods.ProviderRemoveKey, new ProviderRefBody("anthropic"));
        string[] closed =
        [
            (await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<EmptyBody, ProviderListBody>(UiMethods.ProviderList, new EmptyBody()))).Code,
            (await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody("anthropic", Encoding.UTF8.GetBytes(Good))))).Code,
            (await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<ProviderRefBody, ProviderBody>(UiMethods.ProviderCheck, new ProviderRefBody("anthropic")))).Code,
            (await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<ProviderRefBody, ProviderBody>(UiMethods.ProviderRemoveKey, new ProviderRefBody("anthropic")))).Code,
            (await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<ModelShowBody, ModelListBody>(UiMethods.ModelShow, new ModelShowBody("anthropic", false)))).Code,
        ];
        said.AddRange([refused.Message, refused.ToString(), new ProviderSetKeyBody("anthropic", Encoding.UTF8.GetBytes(Good)).ToString()]);

        AssertStoredAndListed(owner, before, stored, after);

        // A refused key: not stored, the provider's own words, the key itself nowhere.
        Assert.Equal(ErrorCodes.ProviderAuthentication.Value, refused.Code);
        Assert.Contains("invalid x-api-key", refused.Message, StringComparison.Ordinal);
        Assert.Equal((stored.Fingerprint8, ProviderWords.CheckOk), (kept.Fingerprint8, kept.Check));
        Assert.Equal((ProviderWords.CheckRefused, true), (revoked.Check, revoked.Connected));
        Assert.Contains("invalid x-api-key", revoked.CheckWords, StringComparison.Ordinal);
        Assert.Equal(ShippedCatalogIds, listed.Providers.Select(static provider => provider.Id).Take(ShippedCatalogIds.Length), StringComparer.Ordinal);
        Assert.Equal((false, null), (removed.Connected, removed.Fingerprint8));
        Assert.All(closed, static code => Assert.Equal(ErrorCodes.RoleNotPermitted.Value, code));

        // The vault's own record of the changes, with the fingerprint only.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal([new SecretSet("provider", "anthropic", stored.Fingerprint8!)], events.OfType<SecretSet>());
        Assert.Single(events.OfType<SecretDeleted>());

        // Every key the provider saw came by its header, from the vault or the staged check.
        Assert.All(_server.Requests, static request => Assert.Equal("GET", request.Method));
        Assert.Contains(_server.Requests, static request => string.Equals(request.Header("x-api-key"), Good, StringComparison.Ordinal));
        Assert.Contains(_server.Requests, static request => string.Equals(request.Header("x-api-key"), Bad, StringComparison.Ordinal));

        string[] frames =
        [
            .. owner.Events.Concat(automation.Events).Select(static frame => frame.Body?.GetRawText() ?? string.Empty),
            .. ((object[])[before, stored, after, kept, revoked, listed, removed]).Select(static body => IpcBody.Encode(body).GetRawText()),
            .. said,
        ];
        Assert.All(frames, static frame => Assert.Empty(Leaks(Encoding.UTF8.GetBytes(frame))));

        await bench.StopAsync();
        JournalVerification verified = SqliteJournal.Verify(bench.Options.JournalDirectory, Ct);
        Assert.True(verified.IsValid, verified.Detail);
        string[] files = Directory.GetFiles(bench.Options.DataDirectory, "*", SearchOption.AllDirectories);
        Assert.Contains(files, static file => file.EndsWith("provider-state.json", StringComparison.Ordinal));
        Assert.All(files, static file => Assert.True(Leaks(File.ReadAllBytes(file)).Count == 0, $"{file} holds a key"));
    }

    /// <summary>No model before; the key, trimmed, checked and stored with no question; the picker's models and the default after.</summary>
    private static void AssertStoredAndListed(TestClient owner, ModelListBody before, ProviderBody stored, ModelListBody after)
    {
        Assert.Null(before.Default);
        Assert.Equal((true, ProviderWords.CheckOk, false), (stored.Connected, stored.Check, stored.Tested));
        Assert.Matches("^[0-9a-f]{8}$", stored.Fingerprint8);
        Assert.NotNull(stored.KeySavedAt);
        Assert.Empty(owner.ControlQuestions);
        ModelInfoBody opus = Assert.Single(stored.Models);
        Assert.Equal(("anthropic", "claude-opus-5-5", true), (opus.Id, opus.Model, opus.Available));
        Assert.Equal(["low", "medium", "high", "max"], opus.Reasoning.Levels.Select(static level => level.Value), StringComparer.Ordinal);
        Assert.Equal(("medium", true), (opus.Reasoning.Default, opus.Reasoning.Controllable));
        Assert.Equal(("anthropic", "anthropic", "high"), (after.Default, after.InUse, after.Effort));
        Assert.Contains(after.Models!, static model => model is { Id: "anthropic", Available: true, Provider: "anthropic" });
        Assert.Contains(after.Models!, static model => model is { Id: "claude-sonnet-5-5", Available: false });
    }

    private static readonly string[] ShippedCatalogIds = ["anthropic", "openai", "google", "xai", "deepseek", "mistral", "moonshot", "openrouter", "openai-compatible"];

    /// <summary>The fixture's Anthropic: one model for the good key, a refusal that echoes any other.</summary>
    private FixtureAnswer Answer(FixtureRequest request)
    {
        string? key = request.Header("x-api-key");
        if (_refuseAll || !string.Equals(key, Good, StringComparison.Ordinal))
        {
            return FixtureAnswer.Text(401, "{\"type\":\"error\",\"error\":{\"type\":\"authentication_error\",\"message\":\"invalid x-api-key " + key + "\"}}", new KeyValuePair<string, string>("Content-Type", "application/json"));
        }

        return FixtureAnswer.Text(
            200,
            """{"data":[{"id":"claude-opus-5-5","display_name":"Claude Opus 5.5","max_input_tokens":1000000,"max_tokens":128000,"capabilities":{"effort":{"supported":true,"low":{"supported":true},"medium":{"supported":true},"high":{"supported":true},"max":{"supported":true}}}}],"has_more":false}""",
            new KeyValuePair<string, string>("Content-Type", "application/json"));
    }

    /// <summary>The forms of either key found in <paramref name="bytes"/>.</summary>
    private static List<string> Leaks(byte[] bytes)
    {
        var found = new List<string>();
        foreach (string key in (string[])[Good, Bad])
        {
            (string Name, byte[] Form)[] forms =
            [
                ("utf-8", Encoding.UTF8.GetBytes(key)),
                ("utf-16", Encoding.Unicode.GetBytes(key)),
                ("base64", Encoding.ASCII.GetBytes(Convert.ToBase64String(Encoding.UTF8.GetBytes(key)))),
                ("base64 padded", Encoding.ASCII.GetBytes(Convert.ToBase64String(Encoding.UTF8.GetBytes("  " + key + "\n")))),
            ];
            found.AddRange(forms.Where(form => bytes.AsSpan().IndexOf(form.Form) >= 0).Select(form => form.Name));
        }

        return found;
    }
}
