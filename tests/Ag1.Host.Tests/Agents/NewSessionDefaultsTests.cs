using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Host.Agents;
using Ag1.Host.Providers;
using Ag1.Host.Providers.Catalog;
using Ag1.Host.Tests.Support;
using Ag1.Kernel;
using Ag1.Testing;
using Ag1.Testing.Manifest;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Agents;

/// <summary>
/// What new sessions start with (2026-12-03): the reasoning level the owner gives new sessions of each model and whether Ultra is on for
/// new sessions whose model offers it (off by default). A session created without a level of its own takes them as its own, so a later
/// change leaves it as it is; a level the model lacks is refused before anything is written; both are read, set and announced through
/// <c>session.settings</c>, kept with the model choices and the agents settings.
/// </summary>
public sealed class NewSessionDefaultsTests : IAsyncDisposable
{
    private readonly string _folder = TestManifest.CreateFolder("ag1s-defaults-");
    private readonly SequentialIdSource _ids = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync()
    {
        TestManifest.DeleteFolder(_folder);
        return ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("{\"version\":1,\"sessions\":{\"broken\":null}}")]
    public async Task Damaged_choices_cannot_redirect_a_chat_or_be_overwritten(string damaged)
    {
        var store = new ModelStore(_folder);
        var catalog = new ModelCatalog(store);
        catalog.Choose(null, "anthropic", null);
        SessionId session = SessionId.New(_ids);
        await File.WriteAllTextAsync(store.ChoicesPath, damaged, Ct);
        Assert.Throws<Ag1Exception>(() => catalog.For(session, pin: true));
        Assert.Throws<Ag1Exception>(() => catalog.Choose(session, "anthropic", null));
        Assert.Equal(damaged, await File.ReadAllTextAsync(store.ChoicesPath, Ct));
    }

    [Fact]
    public void A_session_never_follows_a_missing_profile_to_a_default_or_a_new_endpoint()
    {
        var catalog = new ModelCatalog(new ModelStore(_folder));
        var selected = Domain.Providers.ProviderProfile.LocalDefault with { Id = "chosen" };
        catalog.Put(selected, makeDefault: true);
        SessionId session = SessionId.New(_ids);
        Assert.Equal(selected.Id, catalog.For(session, pin: true).Profile!.Id);
        catalog.Choose(null, "anthropic", null);
        catalog.Remove(selected.Id);
        Assert.Null(catalog.For(session, pin: true).Profile);
        Assert.Equal("anthropic", catalog.For(null).Profile!.Id);

        var reopened = new ModelCatalog(new ModelStore(_folder));
        reopened.Put(selected with { BaseUrl = new Uri("http://127.0.0.1:9080") }, makeDefault: false);
        Assert.Null(reopened.For(session, pin: true).Profile);
        reopened.Put(selected, makeDefault: false);
        Assert.Equal(selected.Id, reopened.For(session).Profile!.Id);
    }

    [Fact]
    public async Task A_new_session_takes_the_level_set_for_its_model_and_keeps_it_when_the_level_changes_later()
    {
        await using ProviderDirectory directory = await DirectoryAsync("deepseek");
        var catalog = new ModelCatalog(new ModelStore(_folder), directory: directory);
        SessionModels models = Models(catalog, new AgentSettings(_folder));

        ModelEffort before = catalog.For(null).Effort;
        catalog.SetDefaultLevel("deepseek-v4-pro", "max");
        KernelOptions first = await models.CreatedAsync(SessionId.New(_ids), Ct);
        SessionId earlier = SessionId.New(_ids);
        await models.CreatedAsync(earlier, Ct);
        catalog.SetDefaultLevel("deepseek-v4-pro", "low");
        KernelOptions later = await models.CreatedAsync(SessionId.New(_ids), Ct);
        KernelOptions kept = await models.OptionsAsync(earlier, Ct);
        MalformedValueException lacking = Assert.Throws<MalformedValueException>(() => catalog.SetDefaultLevel("deepseek-v4-pro", "medium"));

        Assert.Equal(("deepseek-v4-pro", ModelEffort.High), (catalog.For(null).Profile!.Id, before));
        Assert.Equal((ModelEffort.Max, ModelEffort.Low, ModelEffort.Max), (first.Effort, later.Effort, kept.Effort));
        Assert.Equal(ModelEffort.Low, catalog.For(null).Effort);
        Assert.Contains("low, high, max", lacking.Message, StringComparison.Ordinal);
        Assert.Equal("low", Assert.Single(catalog.DefaultLevels()).Value);
        using JsonDocument stored = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(_folder, "provider-choices.json"), Ct));
        Assert.Equal("low", stored.RootElement.GetProperty("levels").GetProperty("deepseek-v4-pro").GetString());
        Assert.Equal("max", stored.RootElement.GetProperty("sessions").GetProperty(earlier.ToString()).GetProperty("effort").GetString());

        catalog.SetDefaultLevel("deepseek-v4-pro", null);
        Assert.Empty(catalog.DefaultLevels());
        Assert.Equal(ModelEffort.High, (await models.CreatedAsync(SessionId.New(_ids), Ct)).Effort);
    }

    [Theory]
    [InlineData("anthropic", true, true)]
    [InlineData("anthropic", false, false)]
    [InlineData("deepseek", true, false)]
    public async Task Ultra_is_on_for_a_new_session_only_when_the_owner_turned_it_on_and_its_model_offers_it(string provider, bool on, bool expected)
    {
        await using ProviderDirectory directory = await DirectoryAsync(provider);
        var settings = new AgentSettings(_folder);
        SessionModels models = Models(new ModelCatalog(new ModelStore(_folder), directory: directory), settings);
        bool before = settings.DefaultUltra;
        settings.SetDefaultUltra(on);
        SessionId session = SessionId.New(_ids);

        KernelOptions options = await models.CreatedAsync(session, Ct);
        settings.SetDefaultUltra(false);

        Assert.False(before);
        Assert.Equal((expected, expected), (options.Ultra, settings.Of(session).Ultra));
        Assert.Equal(expected, (await models.OptionsAsync(session, Ct)).Ultra);
    }

    [Fact]
    public async Task The_defaults_of_new_sessions_are_read_set_and_announced_and_a_wrong_level_changes_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await owner.SubscribeAsync();

        SessionSettingsBody first = await owner.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody());
        Dictionary<string, string?> levels = new(StringComparer.Ordinal) { ["claude-sonnet-5-5"] = "xhigh" };
        SessionSettingsBody set = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(Ultra: true, Levels: levels));
        await owner.WaitForAsync<SessionSettingsBody>(AgentMethods.Changed, static changed => changed is { SessionId: null, DefaultUltra: true });
        Dictionary<string, string?> wrong = new(StringComparer.Ordinal) { ["claude-sonnet-5-5"] = null, ["claude-haiku-5-5"] = "nonsense" };
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(Agents: 8, Levels: wrong)));
        HostCallException notOwner = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(Ultra: false)));
        SessionSettingsBody read = await automation.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody());
        ModelListBody menu = await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("claude-sonnet-5-5"));

        Assert.Equal(((bool?)null, (IReadOnlyDictionary<string, string>?)null), (first.DefaultUltra, first.Levels));
        Assert.Equal((true, "xhigh"), (set.DefaultUltra, set.Levels!["claude-sonnet-5-5"]));
        Assert.Equal((ErrorCodes.TextMalformed.Value, ErrorCodes.RoleNotPermitted.Value), (refused.Code, notOwner.Code));
        Assert.Equal((4, true, "xhigh"), (read.DefaultAgents, read.DefaultUltra, Assert.Single(read.Levels!).Value));
        Assert.Equal("xhigh", menu.Effort);
    }

    private static SessionModels Models(ModelCatalog catalog, AgentSettings settings)
    {
        var egress = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new MemoryStream("{}"u8.ToArray()), 404, "application/json")));
        return new SessionModels(catalog, new KernelOptions(new byte[32]), egress, TimeProvider.System) { Agents = settings };
    }

    private static async Task<ProviderDirectory> DirectoryAsync(params string[] keys)
    {
        var directory = new ProviderDirectory(ShippedCatalog.Shipped, new ProviderStateStore(Path.Combine(Path.GetTempPath(), "ag1s-defaults-never-written")), new Keys(keys), new ScriptedEgress((_, _) => throw new InvalidOperationException("nothing is sent")), TimeProvider.System, detector: null, HostProvider.BuiltIn, readLists: false);
        await directory.RefreshAsync([], force: true, Ct);
        return directory;
    }

    /// <summary>A vault that holds a key for each provider named, and says so; it hands none out.</summary>
    private sealed class Keys(string[] names) : ISecretStore
    {
        public ValueTask<SecretStatus> SetAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) => throw new InvalidOperationException("nothing is stored");

        public ValueTask<string> FingerprintAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) => ValueTask.FromResult("00000000");

        public ValueTask<SecretStatus> StatusAsync(string kind, string name, CancellationToken cancellationToken) =>
            ValueTask.FromResult(names.Contains(name, StringComparer.Ordinal) ? new SecretStatus(true, "0123abcd") : SecretStatus.Absent);

        public ValueTask<bool> DeleteAsync(string kind, string name, CancellationToken cancellationToken) => ValueTask.FromResult(false);
    }
}
